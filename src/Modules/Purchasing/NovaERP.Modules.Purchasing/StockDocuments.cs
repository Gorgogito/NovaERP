using System.Text.RegularExpressions;
using Npgsql;
using NovaERP.Modules.Inventory.Contracts;

namespace NovaERP.Modules.Purchasing;

internal sealed partial class PurchasingStockDocuments : IStockDocumentSource
{
    [GeneratedRegex(@"^([A-Z0-9]{1,4})-([0-9]{1,8})$")] private static partial Regex Guide();

    public async Task<IReadOnlyList<StockDocument>> DocumentsAsync(NpgsqlConnection c, IReadOnlyCollection<Guid> movementIds, CancellationToken ct = default)
    {
        // La recepción se sustenta con la factura de la orden; si aún no llega, con la guía indicada como referencia.
        await using var q = new NpgsqlCommand("""
            select r.inventory_movement_id, i.doc_type_code, i.series, i.doc_number::text, r.journal_number, '02', r.reference
            from purchasing.receipts r
            left join lateral (select doc_type_code, series, doc_number from purchasing.invoices
                               where order_id = r.order_id and reversed_at is null and not is_advance order by issue_date, created_at limit 1) i on true
            where r.inventory_movement_id = any(@ids)
              and not exists (select 1 from purchasing.imports m where m.receipt_id = r.id)
            union all
            select r.inventory_movement_id, '50', m.customs_code, m.dam_number::text, r.journal_number, '18', null
            from purchasing.imports m join purchasing.receipts r on r.id = m.receipt_id
            where r.inventory_movement_id = any(@ids)
            union all
            select inventory_movement_id, doc_type_code, series, doc_number::text, journal_number, case when reason = 'return' then '06' else '99' end, null
            from purchasing.notes where inventory_movement_id = any(@ids)
            union all
            select inventory_movement_id, doc_type_code, series, doc_number::text, journal_number, '99', null
            from purchasing.expenses where inventory_movement_id = any(@ids)
            """, c);
        q.Parameters.AddWithValue("ids", movementIds.ToArray());
        var list = new List<StockDocument>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            string type = "00", series = "0", number = "0";
            if (!r.IsDBNull(1)) { type = r.GetString(1); series = r.GetString(2); number = r.GetString(3); }
            else if (!r.IsDBNull(6) && Guide().Match(r.GetString(6).Trim().ToUpperInvariant()) is { Success: true } g) { type = "09"; series = g.Groups[1].Value; number = g.Groups[2].Value; }
            list.Add(new(r.GetGuid(0), type, series, number, r.GetString(4), r.GetString(5)));
        }
        return list;
    }
}
