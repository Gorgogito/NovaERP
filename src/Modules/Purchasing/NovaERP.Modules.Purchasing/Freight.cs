using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Purchasing.Contracts;

namespace NovaERP.Modules.Purchasing;

/// <summary>
/// Flete de compra (criterios A3.10): forma parte del costo de la mercadería. El gasto va a costos vinculados (609) y se transfiere
/// al stock contra la variación de existencias; lo que corresponde a mercadería ya vendida va al costo de ventas.
/// El flete de venta es un gasto corriente (63) y no pasa por aquí.
/// </summary>
internal static partial class Endpoints
{
    private const string FreightAccountPrefix = "609";

    private sealed record FreightShare(Guid ReceiptId, Guid ItemId, Guid WarehouseId, decimal Quantity, decimal Value);

    private static void MapFreight(RouteGroupBuilder g) =>
        g.MapGet("/receipts", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var q = new NpgsqlCommand("""
                    select r.id, r.number, r.date, o.partner_name, o.number, (select coalesce(sum(coalesce(x.local_amount, x.amount)), 0) from purchasing.receipt_lines x where x.receipt_id = r.id)
                    from purchasing.receipts r join purchasing.orders o on o.id = r.order_id
                    where r.reversed_at is null order by r.date desc, r.number desc limit 100
                    """, c);
                await using var rd = await q.ExecuteReaderAsync(ct);
                var list = new List<AllocatableReceipt>();
                while (await rd.ReadAsync(ct))
                    list.Add(new(rd.GetGuid(0), rd.GetString(1), rd.GetFieldValue<DateOnly>(2), rd.GetString(3), rd.GetString(4), rd.GetDecimal(5)));
                return Results.Ok(list);
            })).RequireAuthorization(PurchasingPermissions.Read);

    /// <summary>Reparte el importe entre las líneas recibidas; la última absorbe el redondeo. Bloquea las recepciones.</summary>
    private static async Task<(List<FreightShare> Shares, string? Error)> AllocateFreightAsync(NpgsqlConnection c, NpgsqlTransaction tx, FreightAllocation freight, decimal amount, CancellationToken ct)
    {
        var ids = freight.ReceiptIds.Distinct().ToArray();
        await using (var q = new NpgsqlCommand("select count(*) from (select 1 from purchasing.receipts where id = any(@ids) and reversed_at is null for update) x", c, tx))
        {
            q.Parameters.AddWithValue("ids", ids);
            if ((long)(await q.ExecuteScalarAsync(ct))! != ids.Length) return ([], "Alguna recepción no existe o está revertida.");
        }
        var lines = new List<(Guid Receipt, Guid Item, Guid Warehouse, decimal Quantity, decimal Value)>();
        await using (var q = new NpgsqlCommand("""
            select rl.receipt_id, ol.item_id, ol.warehouse_id, rl.quantity, coalesce(rl.local_amount, rl.amount)
            from purchasing.receipt_lines rl join purchasing.receipts r on r.id = rl.receipt_id
            join purchasing.order_lines ol on ol.order_id = r.order_id and ol.line_no = rl.line_no
            where rl.receipt_id = any(@ids) and ol.warehouse_id is not null order by r.number, rl.line_no
            """, c, tx))
        {
            q.Parameters.AddWithValue("ids", ids);
            await using var rd = await q.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct)) lines.Add((rd.GetGuid(0), rd.GetGuid(1), rd.GetGuid(2), rd.GetDecimal(3), rd.GetDecimal(4)));
        }
        var byQuantity = freight.Basis == FreightBasis.Quantity;
        var total = lines.Sum(l => byQuantity ? l.Quantity : l.Value);
        if (total <= 0) return ([], "Las recepciones no tienen mercadería sobre la cual repartir el costo.");
        var shares = new List<FreightShare>();
        decimal assigned = 0, weight = 0;
        foreach (var l in lines)
        {
            // Acumulado menos lo ya asignado: la suma de las partes es exactamente el importe.
            weight += byQuantity ? l.Quantity : l.Value;
            var share = PurchaseAmounts.R2(amount * weight / total) - assigned;
            assigned += share;
            shares.Add(new(l.Receipt, l.Item, l.Warehouse, l.Quantity, share));
        }
        return (shares, null);
    }
}
