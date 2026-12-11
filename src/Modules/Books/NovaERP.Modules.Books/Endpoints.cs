using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Sales.Contracts;

namespace NovaERP.Modules.Books;

public sealed record BookRequest(string Book, int Year, int Month);
public sealed record BookPreview(string FileName, int Rows, IReadOnlyList<string> Warnings, IReadOnlyList<string> Blockers);
public sealed record BookFile(Guid Id, string Book, int Year, int Month, string FileName, string Sha256, int Rows, DateTimeOffset CreatedAt, string? Receipt, DateTimeOffset? SubmittedAt);
public sealed record SubmitBookRequest(string Receipt);

internal sealed record Sources(IAccountingBooks Accounting, ISalesRegister Sales, IPurchaseRegister Purchases, IElectronicInvoicing Electronic, IParameters Parameters,
    IStockBook Stock, IEnumerable<IStockDocumentSource> StockDocuments, IItemLookup Items);
internal sealed record Built(BookPreview Preview, byte[] Content);

internal static class Endpoints
{
    private static readonly Dictionary<string, string> Codes = new() { ["5.1"] = "050100", ["5.3"] = "050300", ["6.1"] = "060100", ["12.1"] = "120100", ["13.1"] = "130100", ["rvie"] = "140400", ["rce"] = "080400" };

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var g = endpoints.MapGroup("/api/books");
        g.MapPost("/preview", (BookRequest r, HttpContext ctx, ITenantDatabase db, IAccountingBooks a, ISalesRegister s, IPurchaseRegister p, IElectronicInvoicing e, IParameters pars, IStockBook stock, IEnumerable<IStockDocumentSource> docs, IItemLookup items) =>
            db.RunAsync(ctx, async c => await BuildAsync(c, r, new(a, s, p, e, pars, stock, docs, items), ctx.RequestAborted) is var (built, error) && built is null
                ? Problem(error!.Value.Status, error.Value.Message) : Results.Ok(built!.Preview))).RequireAuthorization(BooksPermissions.Read);

        g.MapPost("/files", (BookRequest r, HttpContext ctx, ITenantDatabase db, IAccountingBooks a, ISalesRegister s, IPurchaseRegister p, IElectronicInvoicing e, IParameters pars, IStockBook stock, IEnumerable<IStockDocumentSource> docs, IItemLookup items, IAuditWriter audit) =>
            db.RunAsync(ctx, c => Generate(r, ctx, c, new(a, s, p, e, pars, stock, docs, items), audit))).RequireAuthorization(BooksPermissions.Generate);

        g.MapGet("/files", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(await FilesAsync(c, null, ctx.RequestAborted)))).RequireAuthorization(BooksPermissions.Read);

        g.MapGet("/files/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db) => db.RunAsync(ctx, async c =>
        {
            await using var cmd = new NpgsqlCommand("select file_name, content from books.files where id = @id", c);
            cmd.Parameters.AddWithValue("id", id);
            await using var rd = await cmd.ExecuteReaderAsync(ctx.RequestAborted);
            return await rd.ReadAsync(ctx.RequestAborted) ? Results.File(rd.GetFieldValue<byte[]>(1), "text/plain", rd.GetString(0)) : Results.NotFound();
        })).RequireAuthorization(BooksPermissions.Read);

        g.MapPost("/files/{id:guid}/submit", (Guid id, SubmitBookRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, c => Submit(id, r, ctx, c, audit))).RequireAuthorization(BooksPermissions.Generate);
    }

    private static IResult Problem(int status, string detail) => Results.Problem(detail, statusCode: status);

    private static async Task<(Built? Built, (int Status, string Message)? Error)> BuildAsync(NpgsqlConnection c, BookRequest r, Sources src, CancellationToken ct)
    {
        if (r.Book is null || !Codes.TryGetValue(r.Book, out var code)) return (null, (400, "Libro: 5.1, 5.3, 6.1, 12.1, 13.1, rvie o rce."));
        var today = PeruTime.Today;
        if (r.Year < 2000 || r.Month is < 1 or > 12 || new DateOnly(r.Year, r.Month, 1) > today) return (null, (400, "Periodo inválido."));
        if (await src.Electronic.IssuerIdentityAsync(c, ct) is not { } issuer) return (null, (409, "Faltan el RUC y la razón social del emisor (Facturación electrónica)."));

        var warnings = new List<string>();
        var blockers = new List<string>();
        var sales = await src.Sales.DocumentsAsync(c, r.Year, r.Month, ct);
        var statuses = await src.Electronic.StatusesAsync(c, sales.Select(d => d.Id).ToArray(), ct);
        string? Status(RegisterDocument d) => statuses.GetValueOrDefault(d.Id);
        foreach (var d in sales)
        {
            var name = $"{d.Series}-{d.Number}";
            // Rechazado y revertido queda fuera del registro; sin revertir o sin respuesta, el mes no está cerrado.
            if (Status(d) == "rejected" && !d.Voided) blockers.Add($"{name} fue rechazado y no se ha revertido.");
            else if (Status(d) is "pending" or "send_error") blockers.Add($"{name} aún no tiene respuesta de SUNAT.");
            if (r.Book == "rvie" && d.OperationDate is { } op && (op.Year, op.Month) != (r.Year, r.Month) && Status(d) != "rejected")
                warnings.Add($"{name} reemplaza a un rechazado y la operación es de {op.Month:00}/{op.Year}: confirme con su contador en qué periodo declara el IGV.");
        }
        if (r.Book is not ("rvie" or "rce"))
        {
            // En los libros contables esto no impide generar, pero conviene resolverlo antes de presentar.
            warnings.AddRange(blockers);
            blockers.Clear();
            if (!await src.Accounting.IsPeriodClosedAsync(c, r.Year, r.Month, ct)) warnings.Add("El periodo contable sigue abierto: ciérrelo antes de presentar.");
        }
        else if (new DateOnly(r.Year, r.Month, 1).AddMonths(1) > today) warnings.Add("El mes aún no termina.");

        // Filas de un libro de movimientos para un mes cualquiera (también para buscar anotaciones omitidas).
        async Task<List<string[]>> Movements(int year, int month, List<string> notes, List<string> stops) => r.Book switch
        {
            "5.1" => (await src.Accounting.LinesAsync(c, year, month, ct)).Select(l => Formats.Journal(l, year, month)).ToList(),
            "6.1" => (await src.Accounting.LinesAsync(c, year, month, ct)).OrderBy(l => l.AccountCode, StringComparer.Ordinal).ThenBy(l => l.EntryDate)
                .Select(l => Formats.Journal(l, year, month)).ToList(),
            _ => await InventoryBooks.RowsAsync(c, src, year, month, r.Book == "13.1",
                (await src.Parameters.GetAsync(c, "books.stock_catalog", new DateOnly(year, month, 1), ct))?.Value ?? "9", notes, stops, ct),
        };

        List<string[]> rows;
        switch (r.Book)
        {
            case "5.1" or "6.1" or "12.1" or "13.1":
                rows = await Movements(r.Year, r.Month, warnings, blockers);
                var late = await OmittedAsync(c, r, Movements, ct);
                if (late.Count > 0) warnings.Add($"Se añaden {late.Count} línea(s) de periodos ya presentados que no figuraban en ellos (estado 8).");
                rows.AddRange(late);
                break;
            case "5.3":
                var chart = (await src.Parameters.GetAsync(c, "books.chart_code", new DateOnly(r.Year, r.Month, 1), ct))?.Value ?? "01";
                rows = (await src.Accounting.AccountsAsync(c, ct)).Select(a => Formats.Account(a, r.Year, r.Month, chart)).ToList();
                break;
            case "rvie":
                rows = sales.Where(d => Status(d) != "rejected").Select(d => Formats.Sale(d, issuer.Ruc, issuer.LegalName, r.Year, r.Month)).ToList();
                break;
            default:
                rows = (await src.Purchases.DocumentsAsync(c, r.Year, r.Month, ct)).Select(d => Formats.Purchase(d, issuer.Ruc, issuer.LegalName, r.Year, r.Month)).ToList();
                var left = await src.Purchases.WithoutCreditAsync(c, r.Year, r.Month, ct);
                if (left > 0) warnings.Add($"{left} boleta(s) o ticket(s) del mes no se incluyen: confírmelo con su contador.");
                break;
        }
        var file = r.Book is "rvie" or "rce" ? Formats.SireName(issuer.Ruc, r.Year, r.Month, code, rows.Count > 0) : Formats.PleName(issuer.Ruc, r.Year, r.Month, code, rows.Count > 0);
        return (new(new(file, rows.Count, warnings, blockers), Formats.Encode(rows)), null);
    }

    /// <summary>
    /// Anotaciones de periodos ya presentados que no estaban en el archivo enviado: se informan ahora con estado 8. El estado 9
    /// (corregir una anotación) no hace falta: los asientos y el kardex son de solo añadir y se corrigen con otro movimiento.
    /// </summary>
    private static async Task<List<string[]>> OmittedAsync(NpgsqlConnection c, BookRequest r,
        Func<int, int, List<string>, List<string>, Task<List<string[]>>> movements, CancellationToken ct)
    {
        var sent = new HashSet<(string, string)>();
        var periods = new List<(int Year, int Month)>();
        await using (var q = new NpgsqlCommand("select year, month, content from books.files where book = @b and submitted_at is not null order by year, month", c))
        {
            q.Parameters.AddWithValue("b", r.Book);
            await using var rd = await q.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
            {
                if ((rd.GetInt32(0), rd.GetInt32(1)).CompareTo((r.Year, r.Month)) < 0) periods.Add((rd.GetInt32(0), rd.GetInt32(1)));
                foreach (var line in Formats.Decode(rd.GetFieldValue<byte[]>(2))) if (line.Length > 3) sent.Add((line[1], line[2]));
            }
        }
        var late = new List<string[]>();
        foreach (var (year, month) in periods)
            foreach (var row in await movements(year, month, [], []))
            {
                if (row[1].StartsWith("SALDO", StringComparison.Ordinal) || sent.Contains((row[1], row[2]))) continue;
                row[0] = $"{r.Year:0000}{r.Month:00}00";
                row[^1] = "8";
                late.Add(row);
            }
        return late;
    }

    private static async Task<IResult> Generate(BookRequest r, HttpContext ctx, NpgsqlConnection c, Sources src, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var (built, error) = await BuildAsync(c, r, src, ct);
        if (built is null) return Problem(error!.Value.Status, error.Value.Message);
        if (built.Preview.Blockers.Count > 0) return Problem(409, string.Join(" ", built.Preview.Blockers.Take(10)));

        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var q = new NpgsqlCommand("select exists(select 1 from books.files where book = @b and year = @y and month = @m and submitted_at is not null)", c, tx))
        {
            q.Parameters.AddWithValue("b", r.Book); q.Parameters.AddWithValue("y", r.Year); q.Parameters.AddWithValue("m", r.Month);
            if ((bool)(await q.ExecuteScalarAsync(ct))!)
                return Problem(409, "Ese libro y periodo ya figuran como presentados. Las correcciones (estados 8 y 9 o ajustes del SIRE) aún no están soportadas.");
        }
        var id = Guid.NewGuid();
        var hash = Convert.ToHexString(SHA256.HashData(built.Content)).ToLowerInvariant();
        await using (var ins = new NpgsqlCommand(
            "insert into books.files(id, book, year, month, file_name, sha256, content, row_count, created_by) values (@id, @b, @y, @m, @f, @h, @c, @n, @by)", c, tx))
        {
            ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("b", r.Book); ins.Parameters.AddWithValue("y", r.Year); ins.Parameters.AddWithValue("m", r.Month);
            ins.Parameters.AddWithValue("f", built.Preview.FileName); ins.Parameters.AddWithValue("h", hash); ins.Parameters.AddWithValue("c", built.Content);
            ins.Parameters.AddWithValue("n", built.Preview.Rows); ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await audit.WriteAsync(c, tx, ctx, "books.generate", "book_file", id.ToString(), new { r.Book, r.Year, r.Month, built.Preview.Rows, hash }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/books/files/{id}", (await FilesAsync(c, id, ct)).Single());
    }

    private static async Task<IResult> Submit(Guid id, SubmitBookRequest r, HttpContext ctx, NpgsqlConnection c, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var receipt = r.Receipt?.Trim() ?? "";
        if (receipt.Length is < 3 or > 100) return Problem(400, "Indique el número de constancia de SUNAT.");
        await using var tx = await c.BeginTransactionAsync(ct);
        try
        {
            await using var up = new NpgsqlCommand("update books.files set receipt = @r, submitted_at = now() where id = @id and submitted_at is null", c, tx);
            up.Parameters.AddWithValue("id", id); up.Parameters.AddWithValue("r", receipt);
            if (await up.ExecuteNonQueryAsync(ct) == 0) return Problem(409, "El archivo no existe o ya figura como presentado.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation) { return Problem(409, "Otro archivo de ese libro y periodo ya figura como presentado."); }
        await audit.WriteAsync(c, tx, ctx, "books.submit", "book_file", id.ToString(), new { receipt }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok((await FilesAsync(c, id, ct)).Single());
    }

    private static async Task<IReadOnlyList<BookFile>> FilesAsync(NpgsqlConnection c, Guid? id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            select id, book, year, month, file_name, sha256, row_count, created_at, receipt, submitted_at
            from books.files where @id::uuid is null or id = @id::uuid order by created_at desc limit 200
            """, c);
        cmd.Parameters.AddWithValue("id", (object?)id ?? DBNull.Value);
        var list = new List<BookFile>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new(r.GetGuid(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetString(4), r.GetString(5), r.GetInt32(6), r.GetFieldValue<DateTimeOffset>(7),
                r.IsDBNull(8) ? null : r.GetString(8), r.IsDBNull(9) ? null : r.GetFieldValue<DateTimeOffset>(9)));
        return list;
    }
}
