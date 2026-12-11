using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Sales.Contracts;

namespace NovaERP.Modules.Sales;

internal sealed class SalesRegister : ISalesRegister
{
    public async Task<IReadOnlyList<RegisterDocument>> DocumentsAsync(NpgsqlConnection c, int year, int month, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("""
            select d.*, exists(select 1 from sales.voidings v where v.source_id = d.id) from (
                select i.id, i.doc_type_code, i.number, i.issue_date, i.due_date, i.partner_doc_type, i.partner_doc_number, i.partner_name,
                       i.taxable, i.exempt, i.unaffected, i.igv, i.total, null::text as mtype, null::text as mnumber, null::date as mdate, i.operation_date, i.currency_code, i.exchange_rate
                from sales.invoices i
                union all
                select n.id, n.doc_type_code, n.number, n.issue_date, null, i.partner_doc_type, i.partner_doc_number, i.partner_name,
                       n.taxable, n.exempt, n.unaffected, n.igv, n.total, i.doc_type_code, i.number, i.issue_date, n.operation_date, n.currency_code, n.exchange_rate
                from sales.notes n join sales.invoices i on i.id = n.invoice_id) d
            where d.issue_date >= @from and d.issue_date < @to order by d.issue_date, d.number
            """, c);
        var from = new DateOnly(year, month, 1);
        cmd.Parameters.AddWithValue("from", from); cmd.Parameters.AddWithValue("to", from.AddMonths(1));
        var list = new List<RegisterDocument>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var (series, number) = Split(r.GetString(2));
            var modified = r.IsDBNull(14) ? default : Split(r.GetString(14));
            var rate = r.GetDecimal(18);
            // En soles, redondeando cada columna; el total es la suma de las columnas.
            decimal taxable = Local(r.GetDecimal(8)), exempt = Local(r.GetDecimal(9)), unaffected = Local(r.GetDecimal(10)), igv = Local(r.GetDecimal(11));
            decimal Local(decimal v) => decimal.Round(v * rate, 2, MidpointRounding.AwayFromZero);
            list.Add(new(r.GetGuid(0), r.GetString(1), series, number, r.GetFieldValue<DateOnly>(3), r.IsDBNull(4) ? null : r.GetFieldValue<DateOnly>(4), r.GetString(5),
                r.IsDBNull(6) ? null : r.GetString(6), r.GetString(7), taxable, exempt, unaffected, igv, taxable + exempt + unaffected + igv,
                r.IsDBNull(13) ? null : r.GetString(13), modified.Item1, modified.Item2, r.IsDBNull(15) ? null : r.GetFieldValue<DateOnly>(15), r.GetBoolean(19), r.IsDBNull(16) ? null : r.GetFieldValue<DateOnly>(16), r.GetString(17), rate));
        }
        return list;
    }

    private static (string, string) Split(string number)
    {
        var dash = number.LastIndexOf('-');
        return dash < 0 ? ("", number) : (number[..dash], number[(dash + 1)..]);
    }
}
