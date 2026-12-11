using Npgsql;
using NovaERP.Modules.Inventory.Contracts;

namespace NovaERP.Modules.Inventory;

internal sealed class StockBook : IStockBook
{
    public async Task<StockLedger> LedgerAsync(NpgsqlConnection c, int year, int month, CancellationToken ct = default)
    {
        var from = new DateOnly(year, month, 1);
        var openings = new List<StockOpening>();
        await using (var q = new NpgsqlCommand("""
            select l.item_id, w.establishment, sum(l.qty_delta), sum(l.value_delta)
            from inventory.ledger l join inventory.warehouses w on w.id = l.warehouse_id
            where l.movement_date < @f group by 1, 2 having sum(l.qty_delta) <> 0 or sum(l.value_delta) <> 0
            """, c))
        {
            q.Parameters.AddWithValue("f", from);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) openings.Add(new(r.GetGuid(0), r.GetString(1), r.GetDecimal(2), r.GetDecimal(3)));
        }
        var rows = new List<StockLedgerRow>();
        await using (var q = new NpgsqlCommand("""
            select l.id, m.id, m.number, m.kind, m.source_type, m.reverses_id, l.movement_date, l.item_id, w.establishment, l.qty_delta, l.value_delta, l.unit_cost
            from inventory.ledger l join inventory.movements m on m.id = l.movement_id join inventory.warehouses w on w.id = l.warehouse_id
            where l.movement_date >= @f and l.movement_date < @t order by l.movement_date, l.id
            """, c))
        {
            q.Parameters.AddWithValue("f", from); q.Parameters.AddWithValue("t", from.AddMonths(1));
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                rows.Add(new(r.GetInt64(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetGuid(5), r.GetFieldValue<DateOnly>(6),
                    r.GetGuid(7), r.GetString(8), r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11)));
        }
        return new(openings, rows);
    }
}
