using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.EInvoicing;

internal static class Endpoints
{
    private static IResult Problem(int status, string m) => Results.Problem(m, statusCode: status);
    private const string Cols = ElectronicInvoicingService.InfoCols;

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/einvoicing");
        MapBatches(g);

        g.MapGet("/issuer", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => await ElectronicInvoicingService.IssuerAsync(c, null, ctx.RequestAborted) is { } i ? Results.Ok(i) : Results.NoContent())).RequireAuthorization(EInvoicePermissions.Read);

        g.MapPut("/issuer", (IssuerDto r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (!PeruDocuments.IsValidRuc(r.Ruc)) return Problem(400, "RUC inválido (11 dígitos con dígito verificador correcto).");
                if (string.IsNullOrWhiteSpace(r.LegalName) || r.LegalName.Length > 200) return Problem(400, "Razón social inválida.");
                if (r.TradeName is { Length: > 200 } || r.Address is { Length: > 300 }) return Problem(400, "Nombre comercial o domicilio demasiado largo.");
                var account = r.DetractionAccount?.Trim();
                if (account is { Length: > 0 } && (account.Length > 20 || !account.All(ch => char.IsAsciiDigit(ch) || ch == '-'))) return Problem(400, "Cuenta de detracciones inválida (dígitos y guiones).");
                await using var tx = await c.BeginTransactionAsync(ct);
                // Cambiar el RUC con comprobantes ya generados dejaría documentos de otro emisor: se bloquea.
                var current = await ElectronicInvoicingService.IssuerAsync(c, tx, ct);
                if (current is not null && current.Ruc != r.Ruc)
                {
                    await using var q = new NpgsqlCommand("select exists(select 1 from einvoicing.documents)", c, tx);
                    if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "No se puede cambiar el RUC del emisor: ya existen comprobantes electrónicos.");
                }
                await using (var cmd = new NpgsqlCommand("""
                    insert into einvoicing.issuer(id, ruc, legal_name, trade_name, address, detraction_account) values (1, @r, @n, @t, @a, @d)
                    on conflict (id) do update set ruc = @r, legal_name = @n, trade_name = @t, address = @a, detraction_account = @d, updated_at = now()
                    """, c, tx))
                {
                    cmd.Parameters.AddWithValue("d", string.IsNullOrEmpty(account) ? DBNull.Value : account);
                    cmd.Parameters.AddWithValue("r", r.Ruc); cmd.Parameters.AddWithValue("n", r.LegalName.Trim());
                    cmd.Parameters.AddWithValue("t", (object?)r.TradeName?.Trim() ?? DBNull.Value); cmd.Parameters.AddWithValue("a", (object?)r.Address?.Trim() ?? DBNull.Value);
                    await cmd.ExecuteNonQueryAsync(ct);
                }
                await audit.WriteAsync(c, tx, ctx, "einvoicing.issuer", "einvoicing_issuer", "1", new { r.Ruc, r.LegalName }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(r with { LegalName = r.LegalName.Trim() });
            })).RequireAuthorization(EInvoicePermissions.Setup);

        g.MapGet("/documents", (HttpContext ctx, ITenantDatabase db, string? status, int? take) =>
            db.RunAsync(ctx, async c =>
            {
                await using var cmd = new NpgsqlCommand($"select {Cols} from einvoicing.documents where (@s::text is null or status = @s::text) order by created_at desc limit @n", c);
                cmd.Parameters.AddWithValue("s", (object?)status ?? DBNull.Value); cmd.Parameters.AddWithValue("n", Math.Clamp(take ?? 50, 1, 200));
                var l = new List<ElectronicDocInfo>();
                await using var r = await cmd.ExecuteReaderAsync(ctx.RequestAborted);
                while (await r.ReadAsync(ctx.RequestAborted)) l.Add(ElectronicInvoicingService.ReadInfo(r));
                return Results.Ok(l);
            })).RequireAuthorization(EInvoicePermissions.Read);

        g.MapGet("/documents/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c =>
            {
                await using var cmd = new NpgsqlCommand($"select {Cols} from einvoicing.documents where id = @id", c);
                cmd.Parameters.AddWithValue("id", id);
                await using var r = await cmd.ExecuteReaderAsync(ctx.RequestAborted);
                return await r.ReadAsync(ctx.RequestAborted) ? Results.Ok(ElectronicInvoicingService.ReadInfo(r)) : Results.NotFound();
            })).RequireAuthorization(EInvoicePermissions.Read);

        // Descargas: XML (firmado si existe) y constancia de recepción (CDR).
        g.MapGet("/documents/{id:guid}/xml", (Guid id, HttpContext ctx, ITenantDatabase db) => Blob(id, ctx, db, "coalesce(xml_signed, xml_unsigned)", "application/xml", ".xml", false))
            .RequireAuthorization(EInvoicePermissions.Read);
        g.MapGet("/documents/{id:guid}/cdr", (Guid id, HttpContext ctx, ITenantDatabase db) => // la constancia de una boleta es la del resumen aceptado que la informó
            Blob(id, ctx, db, "coalesce(cdr, (select b.cdr from einvoicing.batch_items i join einvoicing.batches b on b.id = i.batch_id where i.document_id = documents.id and b.status = 'accepted' order by b.created_at desc limit 1))", "application/zip", ".zip", true))
            .RequireAuthorization(EInvoicePermissions.Read);

        g.MapPost("/documents/{id:guid}/send", (Guid id, HttpContext ctx, ITenantDatabase db, IElectronicInvoicing svc, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                Guid? invoiceId;
                await using (var q = new NpgsqlCommand("select source_id from einvoicing.documents where id = @id", c)) { q.Parameters.AddWithValue("id", id); invoiceId = (Guid?)await q.ExecuteScalarAsync(ct); }
                if (invoiceId is null) return Results.NotFound();
                if (await IsSummaryAsync(c, id, ct)) return Problem(409, "Las boletas y sus notas no se envían una a una: genere el resumen diario.");
                var info = await svc.SendAsync(c, invoiceId.Value, ct);
                await using var tx = await c.BeginTransactionAsync(ct);
                await audit.WriteAsync(c, tx, ctx, "einvoicing.send", "einvoicing_document", id.ToString(), new { info?.Number, info?.Status, info?.ResponseCode }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(info);
            })).RequireAuthorization(EInvoicePermissions.Send);

        // Una boleta (o su nota) con un dato que hace rechazar el resumen no puede corregirse: se saca del resumen
        // quedando como rechazada, y se reemite o se revierte desde Ventas.
        g.MapPost("/documents/{id:guid}/exclude", (Guid id, ExcludeDocumentRequest r, HttpContext ctx, ITenantDatabase db, ElectronicInvoicingService svc, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var reason = r.Reason?.Trim() ?? "";
                if (reason.Length is < 3 or > 100) return Problem(400, "Indique el motivo (3 a 100 caracteres).");
                await using var tx = await c.BeginTransactionAsync(ct);
                var (info, error) = await svc.ExcludeFromSummaryAsync(c, tx, id, reason, ct);
                if (error is not null) return Problem(409, error);
                if (info is null) return Results.NotFound();
                await audit.WriteAsync(c, tx, ctx, "einvoicing.exclude", "einvoicing_document", id.ToString(), new { info.Number, reason }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(info);
            })).RequireAuthorization(EInvoicePermissions.Send);

        // Reintenta en lote los pendientes y con error de envío (no los rechazados: un rechazo se corrige con un comprobante nuevo).
        g.MapPost("/documents/send-pending", (HttpContext ctx, ITenantDatabase db, IElectronicInvoicing svc, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var ids = new List<Guid>();
                await using (var q = new NpgsqlCommand("select source_id from einvoicing.documents where status in ('pending', 'send_error') and delivery = 'direct' order by created_at limit 20", c))
                await using (var r = await q.ExecuteReaderAsync(ct)) while (await r.ReadAsync(ct)) ids.Add(r.GetGuid(0));
                var results = new List<ElectronicDocInfo>();
                foreach (var i in ids) if (await svc.SendAsync(c, i, ct) is { } info) results.Add(info);
                await using var tx = await c.BeginTransactionAsync(ct);
                await audit.WriteAsync(c, tx, ctx, "einvoicing.send_pending", "einvoicing_document", "batch", new { count = results.Count, accepted = results.Count(x => x.Status == "accepted") }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(results);
            })).RequireAuthorization(EInvoicePermissions.Send);
    }

    private static async Task<bool> IsSummaryAsync(NpgsqlConnection c, Guid documentId, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("select delivery = 'summary' from einvoicing.documents where id = @id", c);
        q.Parameters.AddWithValue("id", documentId);
        return await q.ExecuteScalarAsync(ct) is true;
    }

    private static void MapBatches(RouteGroupBuilder g)
    {
        g.MapGet("/batches", (HttpContext ctx, ITenantDatabase db, ElectronicInvoicingService svc, int? take) =>
            db.RunAsync(ctx, async c => Results.Ok(await svc.ListBatchesAsync(c, take ?? 50, ctx.RequestAborted)))).RequireAuthorization(EInvoicePermissions.Read);

        // Genera el resumen diario de una fecha y lo envía.
        g.MapPost("/summaries", (CreateSummaryRequest r, HttpContext ctx, ITenantDatabase db, ElectronicInvoicingService svc, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var (ids, error) = await svc.CreateSummariesAsync(c, r.Date, CurrentUser.Id(ctx), ct);
                if (error is not null) return Problem(409, error);
                if (ids.Count == 0) return Problem(409, "No hay boletas ni notas pendientes de informar para esa fecha.");
                var results = new List<BatchInfo>();
                foreach (var id in ids) if (await svc.ProcessBatchAsync(c, id, ct) is { } b) results.Add(b);
                await using var tx = await c.BeginTransactionAsync(ct);
                await audit.WriteAsync(c, tx, ctx, "einvoicing.summary", "einvoicing_batch", ids[0].ToString(), new { r.Date, batches = results.Select(x => new { x.Code, x.Status }) }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(results);
            })).RequireAuthorization(EInvoicePermissions.Send);

        // Reintenta el envío o vuelve a consultar el ticket.
        g.MapPost("/batches/{id:guid}/process", (Guid id, HttpContext ctx, ITenantDatabase db, ElectronicInvoicingService svc, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var info = await svc.ProcessBatchAsync(c, id, ct);
                if (info is null) return Results.NotFound();
                await using var tx = await c.BeginTransactionAsync(ct);
                await audit.WriteAsync(c, tx, ctx, "einvoicing.batch_process", "einvoicing_batch", id.ToString(), new { info.Code, info.Status }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(info);
            })).RequireAuthorization(EInvoicePermissions.Send);

        g.MapGet("/batches/{id:guid}/xml", (Guid id, HttpContext ctx, ITenantDatabase db) => BatchBlob(id, ctx, db, "coalesce(xml_signed, xml_unsigned)", "application/xml", ".xml"))
            .RequireAuthorization(EInvoicePermissions.Read);
        g.MapGet("/batches/{id:guid}/cdr", (Guid id, HttpContext ctx, ITenantDatabase db) => BatchBlob(id, ctx, db, "cdr", "application/zip", ".zip"))
            .RequireAuthorization(EInvoicePermissions.Read);
    }

    private static Task<IResult> BatchBlob(Guid id, HttpContext ctx, ITenantDatabase db, string column, string contentType, string ext) =>
        db.RunAsync(ctx, async c =>
        {
            await using var cmd = new NpgsqlCommand($"select {column}, kind, issue_date, seq from einvoicing.batches where id = @id", c);
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ctx.RequestAborted);
            if (!await r.ReadAsync(ctx.RequestAborted) || r.IsDBNull(0)) return Results.NotFound();
            var name = SummaryXmlBuilder.Code(r.GetString(1), r.GetFieldValue<DateOnly>(2), r.GetInt32(3)) + ext;
            return Results.File(r.GetFieldValue<byte[]>(0), contentType, name);
        });

    private static Task<IResult> Blob(Guid id, HttpContext ctx, ITenantDatabase db, string column, string contentType, string ext, bool nullIsNotFound) =>
        db.RunAsync(ctx, async c =>
        {
            await using var cmd = new NpgsqlCommand($"select {column}, series, number, doc_type_code from einvoicing.documents where id = @id", c);
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ctx.RequestAborted);
            if (!await r.ReadAsync(ctx.RequestAborted)) return Results.NotFound();
            if (r.IsDBNull(0)) return nullIsNotFound ? Results.NotFound() : Results.NoContent();
            var name = $"{r.GetString(3)}-{r.GetString(1)}-{r.GetInt64(2):00000000}{ext}";
            return Results.File(r.GetFieldValue<byte[]>(0), contentType, name);
        });
}
