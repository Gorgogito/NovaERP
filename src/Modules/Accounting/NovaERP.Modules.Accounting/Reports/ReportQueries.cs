using Npgsql;
using NovaERP.Modules.Accounting.Contracts;

namespace NovaERP.Modules.Accounting.Reports;

internal static class ReportQueries
{
    /// <summary>Libro mayor de una cuenta e incluye sus subcuentas (coincidencia por prefijo del código). Saldo según la naturaleza de la cuenta.</summary>
    public static async Task<LedgerDto?> LedgerAsync(NpgsqlConnection c, string account, DateOnly from, DateOnly to, CancellationToken ct)
    {
        string name, nature;
        await using (var a = new NpgsqlCommand("select name, nature from accounting.accounts where code = @a", c))
        {
            a.Parameters.AddWithValue("a", account);
            await using var r = await a.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            name = r.GetString(0); nature = r.GetString(1);
        }
        var sign = nature == "debit" ? "l.debit - l.credit" : "l.credit - l.debit";
        var like = account + "%";

        decimal opening;
        await using (var o = new NpgsqlCommand($"select coalesce(sum({sign}), 0) from accounting.journal_lines l join accounting.journal_entries e on e.id = l.entry_id where l.account_code like @l and e.entry_date < @f", c))
        {
            o.Parameters.AddWithValue("l", like); o.Parameters.AddWithValue("f", from);
            opening = (decimal)(await o.ExecuteScalarAsync(ct))!;
        }

        var rows = new List<LedgerRow>();
        await using (var q = new NpgsqlCommand($"""
            select e.entry_date, e.number, e.id, coalesce(l.description, e.description), l.debit, l.credit,
                   @o + sum({sign}) over (order by e.entry_date, e.number, l.line_no)
            from accounting.journal_lines l join accounting.journal_entries e on e.id = l.entry_id
            where l.account_code like @l and e.entry_date between @f and @t
            order by e.entry_date, e.number, l.line_no
            """, c))
        {
            q.Parameters.AddWithValue("o", opening); q.Parameters.AddWithValue("l", like); q.Parameters.AddWithValue("f", from); q.Parameters.AddWithValue("t", to);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                rows.Add(new(DateOnly.FromDateTime(r.GetDateTime(0)), r.GetString(1), r.GetGuid(2), r.GetString(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6)));
        }
        return new(account, name, nature, opening, rows, rows.Count > 0 ? rows[^1].Balance : opening);
    }

    /// <summary>Balance de comprobación: movimientos del rango por cuenta de detalle y sus saldos deudor/acreedor.</summary>
    public static async Task<TrialBalanceDto> TrialBalanceAsync(NpgsqlConnection c, DateOnly from, DateOnly to, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("""
            select a.code, a.name, sum(l.debit) d, sum(l.credit) cr
            from accounting.journal_lines l
            join accounting.journal_entries e on e.id = l.entry_id
            join accounting.accounts a on a.code = l.account_code
            where e.entry_date between @f and @t
            group by a.code, a.name order by a.code
            """, c);
        q.Parameters.AddWithValue("f", from); q.Parameters.AddWithValue("t", to);
        var rows = new List<TrialBalanceRow>();
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                decimal d = r.GetDecimal(2), cr = r.GetDecimal(3);
                rows.Add(new(r.GetString(0), r.GetString(1), d, cr, Math.Max(d - cr, 0), Math.Max(cr - d, 0)));
            }
        return new(from, to, rows, rows.Sum(x => x.Debit), rows.Sum(x => x.Credit));
    }

    private static async Task<List<(string Code, string Name, decimal Net)>> NetByAccountAsync(NpgsqlConnection c, string classes, DateOnly? from, DateOnly to, bool creditPositive, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand($"""
            select a.code, a.name, coalesce(sum({(creditPositive ? "l.credit - l.debit" : "l.debit - l.credit")}), 0)
            from accounting.journal_lines l
            join accounting.journal_entries e on e.id = l.entry_id
            join accounting.accounts a on a.code = l.account_code
            where left(a.code, 1) = any(@cl) and a.code not like '79%' and e.entry_date <= @t and (@f::date is null or e.entry_date >= @f::date)
            group by a.code, a.name having sum(l.debit) + sum(l.credit) > 0 order by a.code
            """, c);
        q.Parameters.AddWithValue("cl", classes.Select(ch => ch.ToString()).ToArray());
        q.Parameters.AddWithValue("t", to); q.Parameters.AddWithValue("f", (object?)from ?? DBNull.Value);
        var list = new List<(string, string, decimal)>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add((r.GetString(0), r.GetString(1), r.GetDecimal(2)));
        return list;
    }

    private static StatementSection Section(string title, List<(string Code, string Name, decimal Net)> rows)
        => new(title, rows.Select(r => new StatementLine(r.Code, r.Name, r.Net)).ToList(), rows.Sum(r => r.Net));

    public static async Task<IncomeStatementDto> IncomeStatementAsync(NpgsqlConnection c, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var income = Section("Ingresos (clase 7)", await NetByAccountAsync(c, "7", from, to, true, ct));
        var expenses = Section("Gastos (clase 6)", await NetByAccountAsync(c, "6", from, to, false, ct));
        return new(from, to, income, expenses, income.Total - expenses.Total);
    }

    /// <summary>Saldos acumulados a la fecha. El resultado del ejercicio en curso (clases 6 y 7 acumuladas) se muestra aparte para que el balance cuadre.</summary>
    public static async Task<BalanceSheetDto> BalanceSheetAsync(NpgsqlConnection c, DateOnly asOf, CancellationToken ct)
    {
        var assets = Section("Activo (clases 1 a 3)", await NetByAccountAsync(c, "123", null, asOf, false, ct));
        var liabilities = Section("Pasivo (clase 4)", await NetByAccountAsync(c, "4", null, asOf, true, ct));
        var equity = Section("Patrimonio (clase 5)", await NetByAccountAsync(c, "5", null, asOf, true, ct));
        var result = (await NetByAccountAsync(c, "7", null, asOf, true, ct)).Sum(x => x.Net) - (await NetByAccountAsync(c, "6", null, asOf, false, ct)).Sum(x => x.Net);
        return new(asOf, assets, liabilities, equity, result, assets.Total, liabilities.Total + equity.Total + result);
    }
}
