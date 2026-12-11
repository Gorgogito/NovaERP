using NovaERP.BuildingBlocks.Persistence;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.BuildingBlocks;

namespace NovaERP.Modules.Inventory;

internal static partial class Endpoints
{
    private static IResult Problem(int status, string m) => Results.Problem(m, statusCode: status);
    [GeneratedRegex("^[A-Z0-9]{1,10}$")] private static partial Regex WhCode();
    [GeneratedRegex("^[0-9]{4}$")] private static partial Regex Establishment();

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/inventory");

        // ---------- almacenes ----------
        g.MapGet("/warehouses", (HttpContext ctx, ITenantDatabase db) => db.RunAsync(ctx, async c => Results.Ok(await Queries.WarehousesAsync(c, ctx.RequestAborted)))).RequireAuthorization(InventoryPermissions.Read);

        g.MapPost("/warehouses", (SaveWarehouseRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) => db.RunAsync(ctx, async c =>
        {
            var ct = ctx.RequestAborted;
            if (!WhCode().IsMatch(r.Code ?? "") || string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 100) return Problem(400, "Almacén inválido (código A-Z/0-9 hasta 10; nombre obligatorio).");
            var establishment = r.Establishment?.Trim() ?? "0000";
            if (!Establishment().IsMatch(establishment)) return Problem(400, "El establecimiento anexo son 4 dígitos (0000 domicilio fiscal, 9999 de un tercero).");
            var id = Guid.NewGuid();
            await using var tx = await c.BeginTransactionAsync(ct);
            await using (var cmd = new NpgsqlCommand("insert into inventory.warehouses(id, code, name, establishment) values (@id, @c, @n, @e)", c, tx))
            {
                cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("c", r.Code!); cmd.Parameters.AddWithValue("n", r.Name.Trim()); cmd.Parameters.AddWithValue("e", establishment);
                try { await cmd.ExecuteNonQueryAsync(ct); } catch (PostgresException e) when (e.SqlState == "23505") { return Problem(409, "Ya existe un almacén con ese código."); }
            }
            await audit.WriteAsync(c, tx, ctx, "warehouse.create", "warehouse", id.ToString(), new { r.Code, r.Name }, ct);
            await tx.CommitAsync(ct);
            return Results.Created($"/api/inventory/warehouses/{id}", new WarehouseDto(id, r.Code!, r.Name.Trim(), true, establishment));
        })).RequireAuthorization(InventoryPermissions.Manage);

        g.MapPut("/warehouses/{id:guid}", (Guid id, SaveWarehouseRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) => db.RunAsync(ctx, async c =>
        {
            var ct = ctx.RequestAborted;
            if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 100) return Problem(400, "Nombre inválido.");
            if (r.Establishment is not null && !Establishment().IsMatch(r.Establishment)) return Problem(400, "El establecimiento anexo son 4 dígitos.");
            await using var tx = await c.BeginTransactionAsync(ct);
            if (!r.IsActive)
            {
                await using var chk = new NpgsqlCommand("select exists (select 1 from inventory.balances where warehouse_id = @w and quantity > 0)", c, tx);
                chk.Parameters.AddWithValue("w", id);
                if ((bool)(await chk.ExecuteScalarAsync(ct))!) return Problem(409, "El almacén tiene stock; transfiéralo antes de desactivarlo.");
            }
            await using (var cmd = new NpgsqlCommand("update inventory.warehouses set name = @n, is_active = @a, establishment = coalesce(@e, establishment) where id = @id", c, tx))
            {
                cmd.Parameters.AddWithValue("n", r.Name.Trim()); cmd.Parameters.AddWithValue("a", r.IsActive); cmd.Parameters.AddWithValue("id", id);
                cmd.Parameters.Add(new NpgsqlParameter("e", NpgsqlTypes.NpgsqlDbType.Text) { Value = (object?)r.Establishment ?? DBNull.Value });
                if (await cmd.ExecuteNonQueryAsync(ct) == 0) return Results.NotFound();
            }
            await audit.WriteAsync(c, tx, ctx, "warehouse.update", "warehouse", id.ToString(), new { r.Name, r.IsActive }, ct);
            await tx.CommitAsync(ct);
            return Results.Ok((await Queries.WarehousesAsync(c, ct)).First(w => w.Id == id));
        })).RequireAuthorization(InventoryPermissions.Manage);

        // ---------- movimientos ----------
        g.MapGet("/movements", (HttpContext ctx, ITenantDatabase db, DateOnly? from, DateOnly? to, string? before, string? kind) =>
            db.RunAsync(ctx, async c => Results.Ok(await Queries.ListAsync(c, ctx.Response, ListPage.From(ctx.Request), from, to, before, kind, ctx.RequestAborted)))).RequireAuthorization(InventoryPermissions.Read);

        g.MapGet("/movements/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db, IItemLookup items) =>
            db.RunAsync(ctx, async c => await Queries.GetAsync(c, items, id, ctx.RequestAborted) is { } m ? Results.Ok(m) : Results.NotFound())).RequireAuthorization(InventoryPermissions.Read);

        g.MapPost("/movements", (CreateMovementRequest r, HttpContext ctx, ITenantDatabase db, InventoryService svc, IItemLookup items, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var res = await svc.PostAsync(c, tx, new(r.Kind ?? "", r.Date, r.Reason, "manual", r.Reference, r.Lines ?? []), CurrentUser.Id(ctx), ct);
                if (!res.Ok) return Problem(res.Error!.StartsWith("Stock insuficiente") ? 409 : 400, res.Error!);
                await audit.WriteAsync(c, tx, ctx, "inventory.post", "movement", res.Movement!.Id.ToString(), new { number = res.Movement.Number, r.Kind, r.Date }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/inventory/movements/{res.Movement.Id}", await Queries.GetAsync(c, items, res.Movement.Id, ct));
            })).RequireAuthorization(InventoryPermissions.Post);

        g.MapPost("/movements/{id:guid}/reverse", (Guid id, ReverseMovementRequest r, HttpContext ctx, ITenantDatabase db, InventoryService svc, IItemLookup items, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                // Los movimientos de ventas y compras se deshacen anulando su documento (que revierte también el asiento).
                await using (var src = new NpgsqlCommand("select source_type from inventory.movements where id = @id and kind <> 'reversal'", c, tx))
                {
                    src.Parameters.AddWithValue("id", id);
                    if (await src.ExecuteScalarAsync(ct) is string source && source != "manual")
                        return Problem(409, "El movimiento lo generó un documento de ventas o compras: anúlelo desde ese documento.");
                }
                var (res, msg, status) = await svc.ReverseAsync(c, tx, id, r.Date ?? PeruTime.Today, r.Reason, CurrentUser.Id(ctx), ct);
                if (status == 404) return Results.NotFound();
                if (status != 201) return Problem(status, msg ?? "No se pudo revertir.");
                await audit.WriteAsync(c, tx, ctx, "inventory.reverse", "movement", id.ToString(), new { reversal = res!.Movement!.Number, r.Reason }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/inventory/movements/{res.Movement.Id}", await Queries.GetAsync(c, items, res.Movement.Id, ct));
            })).RequireAuthorization(InventoryPermissions.Post);

        // ---------- consultas ----------
        g.MapGet("/stock", (HttpContext ctx, ITenantDatabase db, IItemLookup items, Guid? itemId, Guid? warehouseId) =>
            db.RunAsync(ctx, async c => Results.Ok(await Queries.StockAsync(c, items, itemId, warehouseId, ctx.RequestAborted)))).RequireAuthorization(InventoryPermissions.Read);

        g.MapGet("/kardex", (HttpContext ctx, ITenantDatabase db, IItemLookup items, Guid itemId, Guid warehouseId, DateOnly from, DateOnly to) =>
            db.RunAsync(ctx, async c => to < from ? Problem(400, "El rango de fechas es inválido.")
                : await Queries.KardexAsync(c, items, itemId, warehouseId, from, to, ctx.RequestAborted) is { } k ? Results.Ok(k) : Results.NotFound())).RequireAuthorization(InventoryPermissions.Read);
    }
}
