using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.MasterData;

internal static partial class Endpoints
{
    private const string Unique = "23505", ForeignKey = "23503";
    private static IResult Problem(int status, string m) => Results.Problem(m, statusCode: status);
    [GeneratedRegex("^[A-Z0-9]{1,5}$")] private static partial Regex UomCode();

    private static async Task<(IReadOnlyDictionary<string, object?>? Values, IReadOnlyList<string> Keys, string? Error)> Udf(IUdfValidator v, NpgsqlConnection c, string entity, IReadOnlyDictionary<string, JsonElement>? input, CancellationToken ct)
    {
        var res = await v.ValidateAsync(c, entity, input, ct);
        return res.IsValid ? (res.Values, res.ActiveKeys, null) : (null, res.ActiveKeys, string.Join(" ", res.Errors));
    }

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/masterdata");

        // ---------- unidades de medida ----------
        g.MapGet("/uoms", (HttpContext ctx, ITenantDatabase db) => db.RunAsync(ctx, async c => Results.Ok(await Store.UomsAsync(c, ctx.RequestAborted))))
            .RequireAuthorization(MasterDataPermissions.ItemsRead);
        g.MapPost("/uoms", (SaveUomRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) => db.RunAsync(ctx, async c =>
        {
            var ct = ctx.RequestAborted;
            if (!UomCode().IsMatch(r.Code ?? "") || string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 100) return Problem(400, "Unidad inválida (código A-Z/0-9 hasta 5; nombre obligatorio).");
            await using var tx = await c.BeginTransactionAsync(ct);
            await using (var cmd = new NpgsqlCommand("insert into masterdata.uoms(code, name) values (@c, @n)", c, tx))
            {
                cmd.Parameters.AddWithValue("c", r.Code!); cmd.Parameters.AddWithValue("n", r.Name.Trim());
                try { await cmd.ExecuteNonQueryAsync(ct); } catch (PostgresException e) when (e.SqlState == Unique) { return Problem(409, "Ya existe esa unidad."); }
            }
            await audit.WriteAsync(c, tx, ctx, "uom.create", "uom", r.Code, new { r.Name }, ct);
            await tx.CommitAsync(ct);
            return Results.Created($"/api/masterdata/uoms/{r.Code}", new UomDto(r.Code!, r.Name.Trim(), true));
        })).RequireAuthorization(MasterDataPermissions.ItemsManage);

        // ---------- socios de negocio ----------
        g.MapGet("/partners", (HttpContext ctx, ITenantDatabase db, string? q, string? role, string? after, int? take, bool? active) =>
            db.RunAsync(ctx, async c => Results.Ok(await Store.ListPartnersAsync(c, q, role, after, take ?? 50, active, ctx.RequestAborted)))).RequireAuthorization(MasterDataPermissions.PartnersRead);

        g.MapGet("/partners/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => await Store.GetPartnerAsync(c, id, null, ctx.RequestAborted) is { } p ? Results.Ok(p) : Results.NotFound())).RequireAuthorization(MasterDataPermissions.PartnersRead);

        g.MapPost("/partners", (SavePartnerRequest r, HttpContext ctx, ITenantDatabase db, IUdfValidator udf, INumberSeries numbering, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (Rules.Partner(r) is { } why) return Problem(400, why);
                var (values, _, err) = await Udf(udf, c, "md.partner", r.Udf, ct);
                if (err is not null) return Problem(400, err);
                await using var tx = await c.BeginTransactionAsync(ct);
                await numbering.EnsureAsync(c, tx, "masterdata.partner", "SN", ct);
                var code = (await numbering.NextAsync(c, tx, "masterdata.partner", "SN", ct)).Formatted;
                var id = Guid.NewGuid();
                try { await Store.InsertPartnerAsync(c, tx, id, code, r, values!, ct); }
                catch (PostgresException e) when (e.SqlState == Unique) { return Problem(409, "Ya existe un socio con ese documento."); }
                await audit.WriteAsync(c, tx, ctx, "partner.create", "partner", id.ToString(), new { code, r.DocType, r.DocNumber, r.LegalName }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/masterdata/partners/{id}", await Store.GetPartnerAsync(c, id, null, ct));
            })).RequireAuthorization(MasterDataPermissions.PartnersManage);

        g.MapPut("/partners/{id:guid}", (Guid id, SavePartnerRequest r, HttpContext ctx, ITenantDatabase db, IUdfValidator udf, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (Rules.Partner(r) is { } why) return Problem(400, why);
                var (values, keys, err) = await Udf(udf, c, "md.partner", r.Udf, ct);
                if (err is not null) return Problem(400, err);
                await using var tx = await c.BeginTransactionAsync(ct);
                try { if (!await Store.UpdatePartnerAsync(c, tx, id, r, values!, keys, ct)) return Results.NotFound(); }
                catch (PostgresException e) when (e.SqlState == Unique) { return Problem(409, "Ya existe un socio con ese documento."); }
                await audit.WriteAsync(c, tx, ctx, "partner.update", "partner", id.ToString(), new { r.DocType, r.DocNumber, r.LegalName, r.IsActive, r.CreditLimit, r.PaymentTermsDays }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.GetPartnerAsync(c, id, null, ct));
            })).RequireAuthorization(MasterDataPermissions.PartnersManage);

        g.MapPost("/partners/{id:guid}/contacts", (Guid id, SaveContactRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (Rules.Contact(r) is { } why) return Problem(400, why);
                await using var tx = await c.BeginTransactionAsync(ct);
                if (await Store.AddContactAsync(c, tx, id, r, ct) is null) return Results.NotFound();
                await audit.WriteAsync(c, tx, ctx, "partner.contact_add", "partner", id.ToString(), new { r.Name }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/masterdata/partners/{id}", await Store.GetPartnerAsync(c, id, null, ct));
            })).RequireAuthorization(MasterDataPermissions.PartnersManage);

        g.MapDelete("/partners/{id:guid}/contacts/{contactId:guid}", (Guid id, Guid contactId, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                if (!await Store.DeleteContactAsync(c, tx, id, contactId, ct)) return Results.NotFound();
                await audit.WriteAsync(c, tx, ctx, "partner.contact_remove", "partner", id.ToString(), new { contactId }, ct);
                await tx.CommitAsync(ct);
                return Results.NoContent();
            })).RequireAuthorization(MasterDataPermissions.PartnersManage);

        // ---------- artículos ----------
        g.MapGet("/items", (HttpContext ctx, ITenantDatabase db, string? q, string? kind, string? after, int? take, bool? active, string? use) =>
            db.RunAsync(ctx, async c => use is not (null or "sale" or "purchase") ? Problem(400, "El uso es sale o purchase.")
                : Results.Ok(await Store.ListItemsAsync(c, q, kind, after, take ?? 50, active, use, ctx.RequestAborted)))).RequireAuthorization(MasterDataPermissions.ItemsRead);

        g.MapGet("/items/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => await Store.GetItemAsync(c, id, ctx.RequestAborted) is { } i ? Results.Ok(i) : Results.NotFound())).RequireAuthorization(MasterDataPermissions.ItemsRead);

        g.MapPost("/items", (SaveItemRequest r, HttpContext ctx, ITenantDatabase db, IUdfValidator udf, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (Rules.Item(r) is { } why) return Problem(400, why);
                var (values, _, err) = await Udf(udf, c, "md.item", r.Udf, ct);
                if (err is not null) return Problem(400, err);
                var id = Guid.NewGuid();
                await using var tx = await c.BeginTransactionAsync(ct);
                try { await Store.InsertItemAsync(c, tx, id, r, values!, ct); }
                catch (PostgresException e) when (e.SqlState == Unique) { return Problem(409, "Ya existe un artículo con ese código."); }
                catch (PostgresException e) when (e.SqlState == ForeignKey) { return Problem(400, "Unidad de medida inexistente."); }
                await audit.WriteAsync(c, tx, ctx, "item.create", "item", id.ToString(), new { r.Code, r.Name, r.Kind, r.UomCode }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/masterdata/items/{id}", await Store.GetItemAsync(c, id, ct));
            })).RequireAuthorization(MasterDataPermissions.ItemsManage);

        g.MapPut("/items/{id:guid}", (Guid id, SaveItemRequest r, HttpContext ctx, ITenantDatabase db, IUdfValidator udf, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (Rules.Item(r) is { } why) return Problem(400, why);
                var current = await Store.GetItemAsync(c, id, ct);
                if (current is null) return Results.NotFound();
                if (current.Code != r.Code) return Problem(400, "El código de un artículo no se puede cambiar.");
                var (values, keys, err) = await Udf(udf, c, "md.item", r.Udf, ct);
                if (err is not null) return Problem(400, err);
                await using var tx = await c.BeginTransactionAsync(ct);
                try { await Store.UpdateItemAsync(c, tx, id, r, values!, keys, ct); }
                catch (PostgresException e) when (e.SqlState == ForeignKey) { return Problem(400, "Unidad de medida inexistente."); }
                await audit.WriteAsync(c, tx, ctx, "item.update", "item", id.ToString(), new { r.Name, r.Kind, r.UomCode, r.ListPrice, r.IsActive }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.GetItemAsync(c, id, ct));
            })).RequireAuthorization(MasterDataPermissions.ItemsManage);
    }
}
