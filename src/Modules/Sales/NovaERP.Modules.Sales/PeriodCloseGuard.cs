using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;

namespace NovaERP.Modules.Sales;

/// <summary>Un comprobante rechazado sin revertir ni reemitir deja un asiento sin comprobante válido: el mes no se cierra así.</summary>
internal sealed class SalesPeriodCloseGuard(IElectronicInvoicing einvoicing) : IPeriodCloseGuard
{
    public async Task<IReadOnlyList<string>> BlockersAsync(NpgsqlConnection c, int year, int month, CancellationToken ct = default)
    {
        var live = new Dictionary<Guid, string>();
        await using (var cmd = new NpgsqlCommand("""
            select d.id, d.number from (
                select id, number, coalesce(operation_date, issue_date) as day from sales.invoices
                union all select id, number, coalesce(operation_date, issue_date) from sales.notes) d
            where d.day >= @from and d.day < @to and not exists (select 1 from sales.voidings v where v.source_id = d.id)
            order by d.number
            """, c))
        {
            var from = new DateOnly(year, month, 1);
            cmd.Parameters.AddWithValue("from", from); cmd.Parameters.AddWithValue("to", from.AddMonths(1));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) live[r.GetGuid(0)] = r.GetString(1);
        }
        var statuses = await einvoicing.StatusesAsync(c, live.Keys.ToArray(), ct);
        return live.Where(d => statuses.GetValueOrDefault(d.Key) == EDocStatuses.Rejected)
            .Select(d => $"{d.Value} fue rechazado: reemítalo o revierta sus efectos.").ToList();
    }
}
