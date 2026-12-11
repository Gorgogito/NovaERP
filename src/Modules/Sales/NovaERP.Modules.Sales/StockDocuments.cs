using Npgsql;
using NovaERP.Modules.Inventory.Contracts;

namespace NovaERP.Modules.Sales;

internal sealed class SalesStockDocuments : IStockDocumentSource
{
    public async Task<IReadOnlyList<StockDocument>> DocumentsAsync(NpgsqlConnection c, IReadOnlyCollection<Guid> movementIds, CancellationToken ct = default)
    {
        // Un comprobante reemitido comparte el movimiento con el que reemplaza: vale el vigente.
        await using var q = new NpgsqlCommand("""
            select i.inventory_movement_id, i.doc_type_code, i.number, i.journal_number, '01' from sales.invoices i
            where i.inventory_movement_id = any(@ids) and not exists (select 1 from sales.invoices x where x.replaces_id = i.id)
            union all
            select n.inventory_movement_id, n.doc_type_code, n.number, n.journal_number, '05' from sales.notes n
            where n.inventory_movement_id = any(@ids) and not exists (select 1 from sales.notes x where x.replaces_id = n.id)
            union all
            select v.inventory_movement_id, d.doc_type_code, d.number, v.journal_number, case when d.doc_type_code = '07' then '01' else '05' end
            from sales.voidings v
            join (select id, doc_type_code, number from sales.invoices union all select id, doc_type_code, number from sales.notes) d on d.id = v.source_id
            where v.inventory_movement_id = any(@ids)
            """, c);
        q.Parameters.AddWithValue("ids", movementIds.ToArray());
        var list = new List<StockDocument>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var parts = r.GetString(2).Split('-', 2);
            list.Add(new(r.GetGuid(0), r.GetString(1), parts[0], parts.Length > 1 ? parts[1] : "0", r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4)));
        }
        return list;
    }
}
