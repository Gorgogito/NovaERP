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
    private const string Cols = "id, invoice_id, doc_type_code, series, number, status, response_code, response_description, environment, attempts, last_attempt_at, last_error, created_at";

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/einvoicing");

        g.MapGet("/issuer", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => await ElectronicInvoicingService.IssuerAsync(c, null, ctx.RequestAborted) is { } i ? Results.Ok(i) : Results.NoContent())).RequireAuthorization(EInvoicePermissions.Read);

        g.MapPut("/issuer", (IssuerDto r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (!PeruDocuments.IsValidRuc(r.Ruc)) return Problem(400, "RUC inválido (11 dígitos con dígito verificador correcto).");
                if (string.IsNullOrWhiteSpace(r.LegalName) || r.LegalName.Length > 200) return Problem(400, "Razón social inválida.");
                if (r.TradeName is { Length: > 200 } || r.Address is { Length: > 300 }) return Problem(400, "Nombre comercial o domicilio demasiado largo.");
                await using var tx = await c.BeginTransactionAsync(ct);
                // Cambiar el RUC con comprobantes ya generados dejaría documentos de otro emisor: se bloquea.
                var current = await ElectronicInvoicingService.IssuerAsync(c, tx, ct);
                if (current is not null && current.Ruc != r.Ruc)
                {
                    await using var q = new NpgsqlCommand("select exists(select 1 from einvoicing.documents)", c, tx);
                    if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "No se puede cambiar el RUC del emisor: ya existen comprobantes electrónicos.");
                }
                await using (var cmd = new NpgsqlCommand("""
                    insert into einvoicing.issuer(id, ruc, legal_name, trade_name, address) values (1, @r, @n, @t, @a)
                    on conflict (id) do update set ruc = @r, legal_name = @n, trade_name = @t, address = @a, updated_at = now()
                    """, c, tx))
                {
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
        g.MapGet("/documents/{id:guid}/cdr", (Guid id, HttpContext ctx, ITenantDatabase db) => Blob(id, ctx, db, "cdr", "application/zip", ".zip", true))
            .RequireAuthorization(EInvoicePermissions.Read);

        g.MapPost("/documents/{id:guid}/send", (Guid id, HttpContext ctx, ITenantDatabase db, IElectronicInvoicing svc, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                Guid? invoiceId;
                await using (var q = new NpgsqlCommand("select invoice_id from einvoicing.documents where id = @id", c)) { q.Parameters.AddWithValue("id", id); invoiceId = (Guid?)await q.ExecuteScalarAsync(ct); }
                if (invoiceId is null) return Results.NotFound();
                var info = await svc.SendAsync(c, invoiceId.Value, ct);
                await using var tx = await c.BeginTransactionAsync(ct);
                await audit.WriteAsync(c, tx, ctx, "einvoicing.send", "einvoicing_document", id.ToString(), new { info?.Number, info?.Status, info?.ResponseCode }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(info);
            })).RequireAuthorization(EInvoicePermissions.Send);

        // Reintenta en lote los pendientes y con error de envío (no los rechazados: un rechazo se corrige con un comprobante nuevo).
        g.MapPost("/documents/send-pending", (HttpContext ctx, ITenantDatabase db, IElectronicInvoicing svc, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var ids = new List<Guid>();
                await using (var q = new NpgsqlCommand("select invoice_id from einvoicing.documents where status in ('pending', 'send_error') order by created_at limit 20", c))
                await using (var r = await q.ExecuteReaderAsync(ct)) while (await r.ReadAsync(ct)) ids.Add(r.GetGuid(0));
                var results = new List<ElectronicDocInfo>();
                foreach (var i in ids) if (await svc.SendAsync(c, i, ct) is { } info) results.Add(info);
                await using var tx = await c.BeginTransactionAsync(ct);
                await audit.WriteAsync(c, tx, ctx, "einvoicing.send_pending", "einvoicing_document", "batch", new { count = results.Count, accepted = results.Count(x => x.Status == "accepted") }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(results);
            })).RequireAuthorization(EInvoicePermissions.Send);
    }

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
