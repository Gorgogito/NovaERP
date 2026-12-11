using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Purchasing.Contracts;

namespace NovaERP.Modules.Purchasing;

internal sealed class PurchaseRegister : IPurchaseRegister
{
    public async Task<IReadOnlyList<RegisterDocument>> DocumentsAsync(NpgsqlConnection c, int year, int month, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("""
            select * from (
                select i.id, i.doc_type_code, i.series, i.doc_number::text, i.issue_date, i.due_date, o.partner_doc_type, i.partner_doc_number, i.partner_name,
                       i.taxable, i.exempt, i.unaffected, i.igv, i.total, null::text, null::text, null::text, null::date, i.posting_date, i.currency_code, i.exchange_rate
                from purchasing.invoices i join purchasing.orders o on o.id = i.order_id where i.reversed_at is null and i.doc_type_code <> '91'
                union all
                select n.id, n.doc_type_code, n.series, n.doc_number::text, n.issue_date, null, o.partner_doc_type, i.partner_doc_number, i.partner_name,
                       n.taxable, n.exempt, n.unaffected, n.igv, n.total, i.doc_type_code, i.series, i.doc_number::text, i.issue_date, n.posting_date, 'PEN', 1
                from purchasing.notes n join purchasing.invoices i on i.id = n.invoice_id join purchasing.orders o on o.id = i.order_id where n.reversed_at is null
                union all
                select e.id, e.doc_type_code, e.series, e.doc_number::text, e.issue_date, e.due_date, e.partner_doc_type, e.partner_doc_number, e.partner_name,
                       case when e.taxed then e.base else 0 end, 0, case when e.taxed then 0 else e.base end, e.igv, e.total, null, null, null, null, e.posting_date, 'PEN', 1
                from purchasing.expenses e where e.reversed_at is null and e.doc_type_code in ('01', '14')
                union all
                select m.id, '50', m.customs_code, m.dam_number::text, m.date, null, '0', null, m.supplier_name,
                       m.customs_value, 0, 0, m.igv, m.customs_value + m.igv, null, null, null, null, coalesce(m.igv_paid_date, m.date), 'PEN', 1
                from purchasing.imports m where m.reversed_at is null
            ) d(id, dt, series, num, issue, due, pdt, pdn, pname, taxable, exempt, unaffected, igv, total, mt, ms, mn, md, posting, currency, rate)
            where posting >= @from and posting < @to order by posting, series, num
            """, c);
        var from = new DateOnly(year, month, 1);
        cmd.Parameters.AddWithValue("from", from); cmd.Parameters.AddWithValue("to", from.AddMonths(1));
        var list = new List<RegisterDocument>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        DateOnly? D(int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateOnly>(i);
        while (await r.ReadAsync(ct))
        {
            var rate = r.GetDecimal(20);
            decimal Local(int i) => decimal.Round(r.GetDecimal(i) * rate, 2, MidpointRounding.AwayFromZero);   // en soles, columna por columna
            decimal taxable = Local(9), exempt = Local(10), unaffected = Local(11), igv = Local(12);
            list.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetFieldValue<DateOnly>(4), D(5), r.GetString(6), S(7), r.GetString(8),
                taxable, exempt, unaffected, igv, taxable + exempt + unaffected + igv, S(14), S(15), S(16), D(17), false, Currency: r.GetString(19), ExchangeRate: rate));
        }
        return list;
    }

    public async Task<int> WithoutCreditAsync(NpgsqlConnection c, int year, int month, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("select count(*) from purchasing.expenses where reversed_at is null and doc_type_code in ('03', '12') and posting_date >= @from and posting_date < @to", c);
        var from = new DateOnly(year, month, 1);
        cmd.Parameters.AddWithValue("from", from); cmd.Parameters.AddWithValue("to", from.AddMonths(1));
        return (int)(long)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
