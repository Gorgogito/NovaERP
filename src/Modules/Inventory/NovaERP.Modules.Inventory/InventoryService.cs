using Npgsql;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Inventory;

internal sealed class InventoryService(INumberSeries numbering, IItemLookup items, ICostingStrategy costing) : IInventoryPosting
{
    public const string SeriesType = "inventory.movement", SeriesCode = "MV";

    private sealed record Effect(Guid ItemId, Guid WarehouseId, decimal Qty, decimal Value, decimal UnitCost);
    private sealed class Slot { public StockBalance Balance; public DateOnly LastDate; }
    private static MovementResult Fail(string m) => new(null, m);

    public Task<MovementResult> PostAsync(NpgsqlConnection c, NpgsqlTransaction tx, MovementDraft draft, Guid? userId, CancellationToken ct = default)
        => RunAsync(c, tx, draft.Kind, draft.Date, draft.Reason, draft.SourceType, draft.SourceRef, userId, null, draft, null, ct);

    private async Task<MovementResult> RunAsync(NpgsqlConnection c, NpgsqlTransaction tx, string kind, DateOnly date, string? reason, string sourceType, string? sourceRef,
        Guid? userId, Guid? reversesId, MovementDraft? draft, IReadOnlyList<Effect>? reversalEffects, CancellationToken ct)
    {
        if (draft is not null && MovementValidator.Validate(draft) is { Count: > 0 } errors) return Fail(string.Join(" ", errors));
        var isReversal = reversalEffects is not null;

        // Artículos y almacenes (una reversa tolera artículos/almacenes ya inactivos).
        var itemIds = isReversal ? reversalEffects!.Select(e => e.ItemId).Distinct().ToList() : draft!.Lines.Select(l => l.ItemId).Distinct().ToList();
        var whIds = isReversal ? reversalEffects!.Select(e => e.WarehouseId).Distinct().ToList()
                               : draft!.Lines.SelectMany(l => new[] { l.WarehouseId, l.ToWarehouseId ?? l.WarehouseId }).Distinct().ToList();
        var found = await items.FindAsync(c, itemIds, ct);
        foreach (var id in itemIds)
        {
            if (!found.TryGetValue(id, out var it)) return Fail($"Artículo inexistente: {id}.");
            if (!isReversal && it.Kind != "inventory") return Fail($"El artículo {it.Code} no es inventariable.");
            if (!isReversal && !it.IsActive) return Fail($"El artículo {it.Code} está inactivo.");
        }
        await using (var q = new NpgsqlCommand("select id, is_active from inventory.warehouses where id = any(@w)", c, tx))
        {
            q.Parameters.AddWithValue("w", whIds.ToArray());
            var ok = new Dictionary<Guid, bool>();
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) ok[r.GetGuid(0)] = r.GetBoolean(1);
            foreach (var w in whIds)
            {
                if (!ok.TryGetValue(w, out var active)) return Fail("Almacén inexistente.");
                if (!active && !isReversal) return Fail("El almacén está inactivo.");
            }
        }

        // Bloqueo de saldos en orden fijo (evita interbloqueos entre movimientos concurrentes).
        var keys = isReversal ? reversalEffects!.Select(e => (e.ItemId, e.WarehouseId)).Distinct().ToList()
                              : draft!.Lines.SelectMany(l => l.ToWarehouseId is { } to ? new[] { (l.ItemId, l.WarehouseId), (l.ItemId, to) } : new[] { (l.ItemId, l.WarehouseId) }).Distinct().ToList();
        keys = keys.OrderBy(k => k.Item1).ThenBy(k => k.Item2).ToList();
        var slots = new Dictionary<(Guid, Guid), Slot>();
        foreach (var (item, wh) in keys)
        {
            await using (var ins = new NpgsqlCommand("insert into inventory.balances(item_id, warehouse_id) values (@i, @w) on conflict do nothing", c, tx))
            {
                ins.Parameters.AddWithValue("i", item); ins.Parameters.AddWithValue("w", wh);
                await ins.ExecuteNonQueryAsync(ct);
            }
            await using var sel = new NpgsqlCommand("""
                select b.quantity, b.value, coalesce((select max(movement_date) from inventory.ledger l where l.item_id = b.item_id and l.warehouse_id = b.warehouse_id), date '2000-01-01')
                from inventory.balances b where b.item_id = @i and b.warehouse_id = @w for update
                """, c, tx);
            sel.Parameters.AddWithValue("i", item); sel.Parameters.AddWithValue("w", wh);
            await using var r = await sel.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            slots[(item, wh)] = new Slot { Balance = new(r.GetDecimal(0), r.GetDecimal(1)), LastDate = DateOnly.FromDateTime(r.GetDateTime(2)) };
        }
        // El kardex es cronológico: no se admite una fecha anterior al último movimiento del artículo en ese almacén.
        foreach (var (key, slot) in slots)
            if (date < slot.LastDate) return Fail($"La fecha {date:yyyy-MM-dd} es anterior al último movimiento ({slot.LastDate:yyyy-MM-dd}) de uno de los artículos en ese almacén.");

        // Cálculo de efectos
        var effects = new List<Effect>();
        if (isReversal)
        {
            foreach (var e in reversalEffects!)
            {
                var slot = slots[(e.ItemId, e.WarehouseId)];
                var nb = new StockBalance(slot.Balance.Quantity + e.Qty, slot.Balance.Value + e.Value);
                if (nb.Quantity < 0 || nb.Value < 0 || (nb.Quantity == 0 && nb.Value != 0)) return Fail("No se puede revertir: el stock actual no alcanza para deshacer el movimiento.");
                slot.Balance = nb; effects.Add(e);
            }
        }
        else
        {
            foreach (var l in draft!.Lines)
            {
                var src = slots[(l.ItemId, l.WarehouseId)];
                switch (draft.Kind)
                {
                    case MovementKinds.ValueAdjustment:
                    {
                        // Solo la parte que sigue en stock cambia de valor; el resto ya salió y lo asume quien registra (costo de ventas).
                        var share = decimal.Round(l.ValueDelta!.Value * Math.Min(src.Balance.Quantity, l.Quantity) / l.Quantity, 2, MidpointRounding.AwayFromZero);
                        if (share < -src.Balance.Value) share = -src.Balance.Value;
                        src.Balance = new(src.Balance.Quantity, src.Balance.Value + share);
                        effects.Add(new(l.ItemId, l.WarehouseId, 0, share, 0));
                        break;
                    }
                    case MovementKinds.Receipt or MovementKinds.AdjustmentIn:
                    {
                        var r = l.ValueDelta is { } exact ? costing.ReceiveValue(src.Balance, l.Quantity, exact) : costing.Receive(src.Balance, l.Quantity, l.UnitCost!.Value);
                        src.Balance = r.Balance; effects.Add(new(l.ItemId, l.WarehouseId, l.Quantity, r.ValueDelta, l.UnitCost!.Value));
                        break;
                    }
                    default:
                    {
                        var r = costing.Issue(src.Balance, l.Quantity);
                        if (r is null) return Fail($"Stock insuficiente de {found[l.ItemId].Code}: disponible {src.Balance.Quantity}, solicitado {l.Quantity}.");
                        src.Balance = r.Value.Balance; effects.Add(new(l.ItemId, l.WarehouseId, -l.Quantity, r.Value.ValueDelta, r.Value.UnitCost));
                        if (draft.Kind == MovementKinds.Transfer)
                        {
                            var dst = slots[(l.ItemId, l.ToWarehouseId!.Value)];
                            var rr = costing.ReceiveValue(dst.Balance, l.Quantity, -r.Value.ValueDelta);
                            dst.Balance = rr.Balance; effects.Add(new(l.ItemId, l.ToWarehouseId.Value, l.Quantity, rr.ValueDelta, rr.UnitCost));
                        }
                        break;
                    }
                }
            }
        }

        await numbering.EnsureAsync(c, tx, SeriesType, SeriesCode, ct);
        var number = (await numbering.NextAsync(c, tx, SeriesType, SeriesCode, ct)).Formatted;
        var movementId = Guid.NewGuid();
        await using (var h = new NpgsqlCommand("insert into inventory.movements(id, number, kind, movement_date, reason, source_type, source_ref, reverses_id, created_by) values (@id, @n, @k, @d, @r, @st, @sr, @rev, @u)", c, tx))
        {
            h.Parameters.AddWithValue("id", movementId); h.Parameters.AddWithValue("n", number); h.Parameters.AddWithValue("k", kind); h.Parameters.AddWithValue("d", date);
            h.Parameters.AddWithValue("r", (object?)reason?.Trim() ?? DBNull.Value); h.Parameters.AddWithValue("st", sourceType); h.Parameters.AddWithValue("sr", (object?)sourceRef ?? DBNull.Value);
            h.Parameters.AddWithValue("rev", (object?)reversesId ?? DBNull.Value); h.Parameters.AddWithValue("u", (object?)userId ?? DBNull.Value);
            await h.ExecuteNonQueryAsync(ct);
        }

        // El saldo posterior de cada fila se reconstruye aplicando los efectos en el mismo orden.
        var running = keys.ToDictionary(k => k, k => RecomputeStart(slots[k], effects, k));
        var lineNo = 0; var posted = new List<PostedLine>();
        foreach (var e in effects)
        {
            if (e.Qty == 0 && e.Value == 0) { posted.Add(new(e.ItemId, e.WarehouseId, 0, 0, 0)); continue; }     // nada que anotar en el kardex
            var key = (e.ItemId, e.WarehouseId);
            var cur = running[key]; cur = new(cur.Quantity + e.Qty, cur.Value + e.Value); running[key] = cur;
            await using var ins = new NpgsqlCommand("""
                insert into inventory.ledger(movement_id, line_no, item_id, warehouse_id, movement_date, qty_delta, value_delta, unit_cost, balance_qty, balance_value)
                values (@m, @n, @i, @w, @d, @q, @v, @uc, @bq, @bv)
                """, c, tx);
            ins.Parameters.AddWithValue("m", movementId); ins.Parameters.AddWithValue("n", ++lineNo); ins.Parameters.AddWithValue("i", e.ItemId); ins.Parameters.AddWithValue("w", e.WarehouseId);
            ins.Parameters.AddWithValue("d", date); ins.Parameters.AddWithValue("q", e.Qty); ins.Parameters.AddWithValue("v", e.Value); ins.Parameters.AddWithValue("uc", e.UnitCost);
            ins.Parameters.AddWithValue("bq", cur.Quantity); ins.Parameters.AddWithValue("bv", cur.Value);
            await ins.ExecuteNonQueryAsync(ct);
            posted.Add(new(e.ItemId, e.WarehouseId, e.Qty, e.Value, e.UnitCost));
        }
        foreach (var (key, slot) in slots)
        {
            await using var upd = new NpgsqlCommand("update inventory.balances set quantity = @q, value = @v where item_id = @i and warehouse_id = @w", c, tx);
            upd.Parameters.AddWithValue("q", slot.Balance.Quantity); upd.Parameters.AddWithValue("v", slot.Balance.Value);
            upd.Parameters.AddWithValue("i", key.Item1); upd.Parameters.AddWithValue("w", key.Item2);
            await upd.ExecuteNonQueryAsync(ct);
        }
        return new(new PostedMovement(movementId, number, posted), null);
    }

    /// <summary>Saldo inicial de una clave = saldo final menos la suma de los efectos que se le aplicaron.</summary>
    private static StockBalance RecomputeStart(Slot slot, List<Effect> effects, (Guid, Guid) key)
    {
        var q = slot.Balance.Quantity; var v = slot.Balance.Value;
        foreach (var e in effects.Where(e => (e.ItemId, e.WarehouseId) == key)) { q -= e.Qty; v -= e.Value; }
        return new(q, v);
    }

    async Task<MovementResult> IInventoryPosting.ReverseAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid movementId, DateOnly date, string? reason, Guid? userId, CancellationToken ct)
    {
        var (result, message, status) = await ReverseAsync(c, tx, movementId, date, reason, userId, ct);
        return result is { Ok: true } ? result : Fail(status == 404 ? "El movimiento no existe." : message ?? "No se pudo revertir el movimiento.");
    }

    /// <summary>Reversa: deshace exactamente los efectos (cantidad y valor) del movimiento original.</summary>
    public async Task<(MovementResult? Result, string? Message, int Status)> ReverseAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid movementId, DateOnly date, string? reason, Guid? userId, CancellationToken ct)
    {
        string kind; string number;
        await using (var h = new NpgsqlCommand("select kind, number, exists (select 1 from inventory.movements r where r.reverses_id = @id) from inventory.movements where id = @id", c, tx))
        {
            h.Parameters.AddWithValue("id", movementId);
            await using var r = await h.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return (null, null, 404);
            kind = r.GetString(0); number = r.GetString(1);
            if (kind == MovementKinds.Reversal) return (null, "Una reversa no se puede revertir.", 409);
            if (r.GetBoolean(2)) return (null, "El movimiento ya fue revertido.", 409);
        }
        var effects = new List<Effect>();
        await using (var l = new NpgsqlCommand("select item_id, warehouse_id, qty_delta, value_delta, unit_cost from inventory.ledger where movement_id = @id order by line_no desc", c, tx))
        {
            l.Parameters.AddWithValue("id", movementId);
            await using var r = await l.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) effects.Add(new(r.GetGuid(0), r.GetGuid(1), -r.GetDecimal(2), -r.GetDecimal(3), r.GetDecimal(4)));
        }
        var text = $"Reversa de {number}" + (string.IsNullOrWhiteSpace(reason) ? "" : $": {reason.Trim()}");
        try
        {
            var res = await RunAsync(c, tx, MovementKinds.Reversal, date, text.Length > 500 ? text[..500] : text, "reversal", number, userId, movementId, null, effects, ct);
            return res.Ok ? (res, null, 201) : (res, res.Error, 409);
        }
        catch (PostgresException e) when (e.SqlState == "23505") { return (null, "El movimiento ya fue revertido.", 409); }
    }
}
