using Microsoft.AspNetCore.Http;
using NovaERP.BuildingBlocks.Persistence;
using Npgsql;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.MasterData.Contracts;

namespace NovaERP.Modules.Inventory;

internal static class Queries
{
    public static async Task<IReadOnlyList<WarehouseDto>> WarehousesAsync(NpgsqlConnection c, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("select id, code, name, is_active, establishment from inventory.warehouses order by code", c);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<WarehouseDto>();
        while (await r.ReadAsync(ct)) l.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetString(4)));
        return l;
    }

    public static async Task<IReadOnlyList<MovementSummary>> ListAsync(NpgsqlConnection c, HttpResponse response, ListPage page,
        DateOnly? from, DateOnly? to, string? before, string? kind, CancellationToken ct) =>
        await page.ReadAsync(c, response,
            "m.id, m.number, m.kind, m.movement_date, m.reason, exists (select 1 from inventory.movements r where r.reverses_id = m.id)",
            "from inventory.movements m where (@f::date is null or m.movement_date >= @f::date) and (@t::date is null or m.movement_date <= @t::date) and (@b::text is null or m.number < @b::text) and (@k::text is null or m.kind = @k::text)",
            ["m.number", "m.reason", "to_char(m.movement_date, 'DD/MM/YYYY')"],
            new Dictionary<string, string>
            {
                ["number"] = "m.number", ["date"] = "m.movement_date", ["kind"] = "m.kind", ["reason"] = "m.reason",
                ["status"] = "exists (select 1 from inventory.movements r where r.reverses_id = m.id)",
            },
            "m.number desc", "m.id",
            p =>
            {
                p.AddWithValue("f", (object?)from ?? DBNull.Value); p.AddWithValue("t", (object?)to ?? DBNull.Value);
                p.AddWithValue("b", (object?)before ?? DBNull.Value); p.AddWithValue("k", (object?)kind ?? DBNull.Value);
            },
            r => new MovementSummary(r.GetGuid(0), r.GetString(1), r.GetString(2), DateOnly.FromDateTime(r.GetDateTime(3)), r.IsDBNull(4) ? null : r.GetString(4), r.GetBoolean(5)), ct);

    public static async Task<MovementDto?> GetAsync(NpgsqlConnection c, IItemLookup items, Guid id, CancellationToken ct)
    {
        Guid mid = default; string number = "", kind = "", st = ""; string? reason = null, sr = null; Guid? rev = null; DateOnly date = default; bool reversed = false;
        await using (var h = new NpgsqlCommand("""
            select m.id, m.number, m.kind, m.movement_date, m.reason, m.source_type, m.source_ref, m.reverses_id, exists (select 1 from inventory.movements r where r.reverses_id = m.id)
            from inventory.movements m where m.id = @id
            """, c))
        {
            h.Parameters.AddWithValue("id", id);
            await using var r = await h.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            mid = r.GetGuid(0); number = r.GetString(1); kind = r.GetString(2); date = DateOnly.FromDateTime(r.GetDateTime(3));
            reason = r.IsDBNull(4) ? null : r.GetString(4); st = r.GetString(5); sr = r.IsDBNull(6) ? null : r.GetString(6); rev = r.IsDBNull(7) ? null : r.GetGuid(7); reversed = r.GetBoolean(8);
        }
        var raw = new List<(int No, Guid Item, Guid Wh, string WhCode, decimal Q, decimal V, decimal Uc)>();
        await using (var l = new NpgsqlCommand("select l.line_no, l.item_id, l.warehouse_id, w.code, l.qty_delta, l.value_delta, l.unit_cost from inventory.ledger l join inventory.warehouses w on w.id = l.warehouse_id where l.movement_id = @id order by l.line_no", c))
        {
            l.Parameters.AddWithValue("id", id);
            await using var r = await l.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) raw.Add((r.GetInt32(0), r.GetGuid(1), r.GetGuid(2), r.GetString(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6)));
        }
        var info = await items.FindAsync(c, raw.Select(x => x.Item), ct);
        var lines = raw.Select(x => new MovementLineDto(x.No, x.Item, info.GetValueOrDefault(x.Item)?.Code ?? "?", info.GetValueOrDefault(x.Item)?.Name ?? "?", x.Wh, x.WhCode, x.Q, x.V, x.Uc)).ToList();
        return new(mid, number, kind, date, reason, st, sr, rev, reversed, lines);
    }

    public static async Task<IReadOnlyList<StockRow>> StockAsync(NpgsqlConnection c, IItemLookup items, Guid? itemId, Guid? warehouseId, CancellationToken ct)
    {
        var raw = new List<(Guid Item, Guid Wh, string WhCode, decimal Q, decimal V)>();
        await using (var cmd = new NpgsqlCommand("""
            select b.item_id, b.warehouse_id, w.code, b.quantity, b.value from inventory.balances b join inventory.warehouses w on w.id = b.warehouse_id
            where b.quantity > 0 and (@i::uuid is null or b.item_id = @i::uuid) and (@w::uuid is null or b.warehouse_id = @w::uuid) order by w.code, b.item_id
            """, c))
        {
            cmd.Parameters.AddWithValue("i", (object?)itemId ?? DBNull.Value); cmd.Parameters.AddWithValue("w", (object?)warehouseId ?? DBNull.Value);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) raw.Add((r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4)));
        }
        var info = await items.FindAsync(c, raw.Select(x => x.Item), ct);
        return raw.Select(x => new StockRow(x.Item, info.GetValueOrDefault(x.Item)?.Code ?? "?", info.GetValueOrDefault(x.Item)?.Name ?? "?", x.Wh, x.WhCode, x.Q, x.V,
            decimal.Round(x.V / x.Q, 6, MidpointRounding.AwayFromZero)))
            .OrderBy(x => x.WarehouseCode).ThenBy(x => x.ItemCode).ToList();
    }

    public static async Task<KardexDto?> KardexAsync(NpgsqlConnection c, IItemLookup items, Guid itemId, Guid warehouseId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        string whCode;
        await using (var w = new NpgsqlCommand("select code from inventory.warehouses where id = @w", c))
        {
            w.Parameters.AddWithValue("w", warehouseId);
            if ((string?)await w.ExecuteScalarAsync(ct) is not { } code) return null;
            whCode = code;
        }
        var info = (await items.FindAsync(c, [itemId], ct)).GetValueOrDefault(itemId);
        if (info is null) return null;

        decimal oq = 0, ov = 0;
        await using (var o = new NpgsqlCommand("select balance_qty, balance_value from inventory.ledger where item_id = @i and warehouse_id = @w and movement_date < @f order by id desc limit 1", c))
        {
            o.Parameters.AddWithValue("i", itemId); o.Parameters.AddWithValue("w", warehouseId); o.Parameters.AddWithValue("f", from);
            await using var r = await o.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct)) { oq = r.GetDecimal(0); ov = r.GetDecimal(1); }
        }
        var rows = new List<KardexRow>();
        await using (var q = new NpgsqlCommand("""
            select l.movement_date, m.number, m.kind, l.qty_delta, l.unit_cost, l.value_delta, l.balance_qty, l.balance_value
            from inventory.ledger l join inventory.movements m on m.id = l.movement_id
            where l.item_id = @i and l.warehouse_id = @w and l.movement_date between @f and @t order by l.id
            """, c))
        {
            q.Parameters.AddWithValue("i", itemId); q.Parameters.AddWithValue("w", warehouseId); q.Parameters.AddWithValue("f", from); q.Parameters.AddWithValue("t", to);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var d = r.GetDecimal(3);
                rows.Add(new(DateOnly.FromDateTime(r.GetDateTime(0)), r.GetString(1), r.GetString(2), d > 0 ? d : 0, d < 0 ? -d : 0, r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7)));
            }
        }
        return new(itemId, info.Code, info.Name, warehouseId, whCode, oq, ov, rows, rows.Count > 0 ? rows[^1].BalanceQuantity : oq, rows.Count > 0 ? rows[^1].BalanceValue : ov);
    }
}
