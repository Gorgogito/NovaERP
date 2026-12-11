using Npgsql;
using NovaERP.Modules.Accounting.Contracts;

namespace NovaERP.Modules.Accounting.Reports;

internal sealed class AccountingBooks : IAccountingBooks
{
    public async Task<IReadOnlyList<BookJournalLine>> LinesAsync(NpgsqlConnection c, int year, int month, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("""
            select e.number, e.kind, e.entry_date, e.description, l.line_no, l.account_code, l.debit, l.credit, l.description,
                   l.party_doc_type, l.party_doc_number, l.doc_type, l.doc_series, l.doc_number, l.issue_date, l.due_date
            from accounting.journal_entries e join accounting.journal_lines l on l.entry_id = e.id
            where e.year = @y and e.month = @m order by e.entry_date, e.number, l.line_no
            """, c);
        cmd.Parameters.AddWithValue("y", year); cmd.Parameters.AddWithValue("m", month);
        var list = new List<BookJournalLine>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        DateOnly? D(int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateOnly>(i);
        while (await r.ReadAsync(ct))
            list.Add(new(r.GetString(0), r.GetString(1), r.GetFieldValue<DateOnly>(2), r.GetString(3), r.GetInt32(4), r.GetString(5), r.GetDecimal(6), r.GetDecimal(7), S(8),
                S(9), S(10), S(11), S(12), S(13), D(14), D(15)));
        return list;
    }

    public async Task<bool?> IsPostingAsync(NpgsqlConnection c, string code, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("select is_posting from accounting.accounts where code = @c", c);
        cmd.Parameters.AddWithValue("c", code);
        return await cmd.ExecuteScalarAsync(ct) as bool?;
    }

    public async Task<IReadOnlyList<BookAccount>> AccountsAsync(NpgsqlConnection c, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("""
            select code, name from accounting.accounts a
            where length(code) >= 3 and (is_active or exists (select 1 from accounting.journal_lines l where l.account_code = a.code)) order by code
            """, c);
        var list = new List<BookAccount>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new(r.GetString(0), r.GetString(1)));
        return list;
    }

    public async Task<bool> IsPeriodClosedAsync(NpgsqlConnection c, int year, int month, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("select exists(select 1 from accounting.periods where year = @y and month = @m and status = 'closed')", c);
        cmd.Parameters.AddWithValue("y", year); cmd.Parameters.AddWithValue("m", month);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyDictionary<string, string>> ReversalNumbersAsync(NpgsqlConnection c, IReadOnlyCollection<string> numbers, CancellationToken ct = default)
    {
        await using var q = new NpgsqlCommand("""
            select e.number, r.number from accounting.journal_entries e join accounting.journal_entries r on r.reverses_id = e.id where e.number = any(@n)
            """, c);
        q.Parameters.AddWithValue("n", numbers.ToArray());
        var map = new Dictionary<string, string>();
        await using var rd = await q.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct)) map[rd.GetString(0)] = rd.GetString(1);
        return map;
    }
}
