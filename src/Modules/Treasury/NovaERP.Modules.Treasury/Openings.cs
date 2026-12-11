using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Treasury;

/// <summary>Saldos iniciales: crean la deuda o el saldo de banco con su asiento de apertura contra la cuenta puente.</summary>
internal static partial class Endpoints
{
    private const string DefaultCounter = "591";

    private static void MapOpenings(RouteGroupBuilder g)
    {
        g.MapPost("/openings/documents", (OpeningDocumentRequest r, HttpContext ctx, ITenantDatabase db, IPartnerLookup partners, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => OpenDocument(r, ctx, c, partners, journal, openItems, audit))).RequireAuthorization(TreasuryPermissions.Setup);
        g.MapPost("/accounts/{id:guid}/opening", (Guid id, OpeningBalanceRequest r, HttpContext ctx, ITenantDatabase db, IJournalPosting journal, IAuditWriter audit) =>
            db.RunAsync(ctx, c => OpenAccount(id, r, ctx, c, journal, audit))).RequireAuthorization(TreasuryPermissions.Setup);
        g.MapGet("/openings", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(await OpeningsAsync(c, null, ctx.RequestAborted)))).RequireAuthorization(TreasuryPermissions.Read);
        g.MapPost("/openings/{id:guid}/reverse", (Guid id, ReversePaymentRequest r, HttpContext ctx, ITenantDatabase db, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => ReverseOpening(id, r, ctx, c, journal, openItems, audit))).RequireAuthorization(TreasuryPermissions.Setup);
    }

    private static async Task<IReadOnlyList<OpeningDto>> OpeningsAsync(NpgsqlConnection c, Guid? id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            select o.id, o.date, o.account_id, i.id, o.amount, o.journal_number, o.reversed_at is not null
            from treasury.openings o left join treasury.open_items i on i.source_id = o.source_id
            where @id::uuid is null or o.id = @id::uuid order by o.created_at desc limit 500
            """, c);
        cmd.Parameters.AddWithValue("id", (object?)id ?? DBNull.Value);
        var list = new List<OpeningDto>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new(r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.IsDBNull(2) ? null : r.GetGuid(2), r.IsDBNull(3) ? null : r.GetGuid(3), r.GetDecimal(4), r.GetString(5), r.GetBoolean(6)));
        return list;
    }

    private static async Task InsertOpeningAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, DateOnly date, Guid? account, Guid? source, decimal amount, PostedEntry entry, Guid? user, CancellationToken ct)
    {
        await using var ins = new NpgsqlCommand("insert into treasury.openings(id, date, account_id, source_id, amount, journal_entry_id, journal_number, created_by) values (@id, @d, @a, @s, @am, @je, @jn, @by)", c, tx);
        ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("d", date); ins.Parameters.AddWithValue("a", (object?)account ?? DBNull.Value);
        ins.Parameters.AddWithValue("s", (object?)source ?? DBNull.Value); ins.Parameters.AddWithValue("am", amount); ins.Parameters.AddWithValue("je", entry.Id);
        ins.Parameters.AddWithValue("jn", entry.Number); ins.Parameters.AddWithValue("by", (object?)user ?? DBNull.Value);
        await ins.ExecuteNonQueryAsync(ct);
    }

    private static string? CheckAmount(DateOnly date, decimal amount) =>
        date.Year < 2000 || date > PeruTime.Today ? "La fecha de apertura no puede ser futura."
        : amount <= 0 || decimal.Round(amount, 2) != amount || amount > 9_999_999_999m ? "Importe inválido (mayor que cero, 2 decimales)." : null;

    private static async Task<IResult> OpenDocument(OpeningDocumentRequest r, HttpContext ctx, NpgsqlConnection c, IPartnerLookup partners, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        if (CheckAmount(r.Date, r.Amount) is { } why) return Problem(400, why);
        if (r.Kind is not (OpenItemKinds.Receivable or OpenItemKinds.Payable)) return Problem(400, "Tipo de saldo: receivable (por cobrar) o payable (por pagar).");
        var number = r.Number?.Trim().ToUpperInvariant() ?? "";
        var docType = r.DocType?.Trim() ?? "";
        if (number.Length is < 1 or > 30 || docType.Length != 2 || !docType.All(char.IsAsciiDigit)) return Problem(400, "Indique el tipo (2 dígitos) y el número del comprobante.");
        if (r.IssueDate.Year < 2000 || r.IssueDate > r.Date) return Problem(400, "La emisión no puede ser posterior a la fecha de apertura.");
        if (r.DueDate < r.IssueDate) return Problem(400, "El vencimiento no puede ser anterior a la emisión.");
        var partner = await partners.GetAsync(c, r.PartnerId, ct);
        if (partner is null || (r.Kind == OpenItemKinds.Receivable ? !partner.IsCustomer : !partner.IsSupplier)) return Problem(400, "El tercero no existe o no está marcado para este tipo de saldo.");
        var control = r.AccountCode?.Trim() ?? "";
        var counter = string.IsNullOrWhiteSpace(r.CounterAccountCode) ? DefaultCounter : r.CounterAccountCode.Trim();

        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var lk = new NpgsqlCommand("select pg_advisory_xact_lock(hashtext('treasury.openings'))", c, tx)) await lk.ExecuteNonQueryAsync(ct);
        await using (var dup = new NpgsqlCommand("select 1 from treasury.open_items where kind = @k and partner_id = @p and doc_type = @t and number = @n and cancelled_at is null", c, tx))
        {
            dup.Parameters.AddWithValue("k", r.Kind); dup.Parameters.AddWithValue("p", r.PartnerId); dup.Parameters.AddWithValue("t", docType); dup.Parameters.AddWithValue("n", number);
            if (await dup.ExecuteScalarAsync(ct) is not null) return Problem(409, $"El documento {number} ya está registrado.");
        }
        var debit = r.Kind == OpenItemKinds.Receivable;
        var text = $"Saldo inicial {number} — {partner.Name}";
        var lines = new List<JournalLineDraft>
        {
            new(control, debit ? r.Amount : 0, debit ? 0 : r.Amount, text, Document: JournalDocument.For(partner.DocType, partner.DocNumber, docType, number, r.IssueDate, r.DueDate)),
            new(counter, debit ? 0 : r.Amount, debit ? r.Amount : 0, text),
        };
        var je = await journal.PostAsync(c, tx, new(r.Date, text, "treasury.opening", number, lines, Kind: JournalKinds.Opening), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        var source = Guid.NewGuid();
        await openItems.AddAsync(c, tx, new(source, r.Kind, r.PartnerId, partner.Name, docType, number, r.IssueDate, r.DueDate, r.Amount, control, partner.DocType, partner.DocNumber), ct);
        var id = Guid.NewGuid();
        await InsertOpeningAsync(c, tx, id, r.Date, null, source, r.Amount, je.Entry!, CurrentUser.Id(ctx), ct);
        await audit.WriteAsync(c, tx, ctx, "treasury.opening_document", "treasury_opening", id.ToString(), new { number, r.Amount, r.Kind }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/treasury/openings/{id}", (await OpeningsAsync(c, id, ct)).Single());
    }

    private static async Task<IResult> OpenAccount(Guid accountId, OpeningBalanceRequest r, HttpContext ctx, NpgsqlConnection c, IJournalPosting journal, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        if (CheckAmount(r.Date, r.Amount) is { } why) return Problem(400, why);
        var counter = string.IsNullOrWhiteSpace(r.CounterAccountCode) ? DefaultCounter : r.CounterAccountCode.Trim();

        await using var tx = await c.BeginTransactionAsync(ct);
        string ledger, name;
        await using (var q = new NpgsqlCommand("select ledger_code, name, currency_code from treasury.accounts where id = @id and is_active for update", c, tx))
        {
            q.Parameters.AddWithValue("id", accountId);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Results.NotFound();
            if (rd.GetString(2) != "PEN") return Problem(409, "El saldo inicial de una cuenta en moneda extranjera aún no se soporta.");
            ledger = rd.GetString(0); name = rd.GetString(1);
        }
        await using (var dup = new NpgsqlCommand("select 1 from treasury.openings where account_id = @a and reversed_at is null", c, tx))
        {
            dup.Parameters.AddWithValue("a", accountId);
            if (await dup.ExecuteScalarAsync(ct) is not null) return Problem(409, "La cuenta ya tiene saldo inicial: anúlelo antes de registrar otro.");
        }
        var text = $"Saldo inicial de {name}";
        var je = await journal.PostAsync(c, tx, new(r.Date, text, "treasury.opening", null, [new(ledger, r.Amount, 0, text), new(counter, 0, r.Amount, text)], Kind: JournalKinds.Opening), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        var id = Guid.NewGuid();
        await InsertOpeningAsync(c, tx, id, r.Date, accountId, null, r.Amount, je.Entry!, CurrentUser.Id(ctx), ct);
        await audit.WriteAsync(c, tx, ctx, "treasury.opening_account", "treasury_opening", id.ToString(), new { account = name, r.Amount }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/treasury/openings/{id}", (await OpeningsAsync(c, id, ct)).Single());
    }

    private static async Task<IResult> ReverseOpening(Guid id, ReversePaymentRequest r, HttpContext ctx, NpgsqlConnection c, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var reason = r.Reason?.Trim() ?? "";
        if (reason.Length is < 3 or > 200) return Problem(400, "Indique el motivo de la anulación (3 a 200 caracteres).");
        await using var tx = await c.BeginTransactionAsync(ct);
        Guid entry; Guid? source; DateOnly date;
        await using (var q = new NpgsqlCommand("select journal_entry_id, source_id, date, reversed_at is not null from treasury.openings where id = @id for update", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Results.NotFound();
            if (rd.GetBoolean(3)) return Problem(409, "El saldo inicial ya está anulado.");
            entry = rd.GetGuid(0); source = rd.IsDBNull(1) ? null : rd.GetGuid(1); date = rd.GetFieldValue<DateOnly>(2);
        }
        if (source is { } s && await openItems.AppliedAsync(c, tx, s, ct) != 0) return Problem(409, "El documento tiene cobros o pagos aplicados: reviértalos primero.");
        var je = await journal.ReverseAsync(c, tx, entry, date, $"Anulación de saldo inicial: {reason}", CurrentUser.Id(ctx), ct);
        if (!je.Ok) je = await journal.ReverseAsync(c, tx, entry, PeruTime.Today, $"Anulación de saldo inicial: {reason}", CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        await using (var up = new NpgsqlCommand("update treasury.openings set reversed_at = now() where id = @id", c, tx)) { up.Parameters.AddWithValue("id", id); await up.ExecuteNonQueryAsync(ct); }
        if (source is { } src) await openItems.CancelAsync(c, tx, src, ct);
        await audit.WriteAsync(c, tx, ctx, "treasury.opening_reverse", "treasury_opening", id.ToString(), new { reason }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok((await OpeningsAsync(c, id, ct)).Single());
    }
}
