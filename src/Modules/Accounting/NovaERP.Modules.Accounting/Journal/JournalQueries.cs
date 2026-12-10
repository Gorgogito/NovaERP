using Npgsql;
using NovaERP.Modules.Accounting.Contracts;

namespace NovaERP.Modules.Accounting.Journal;

internal static class JournalQueries
{
    public static async Task<JournalEntryDto?> GetAsync(NpgsqlConnection c, Guid id, NpgsqlTransaction? tx, CancellationToken ct)
    {
        await using var h = new NpgsqlCommand("""
            select e.id, e.number, e.entry_date, e.description, e.source_type, e.source_ref, e.reverses_id,
                   exists (select 1 from accounting.journal_entries r where r.reverses_id = e.id)
            from accounting.journal_entries e where e.id = @id
            """, c, tx);
        h.Parameters.AddWithValue("id", id);
        Guid eid = default; string number = "", desc = "", st = ""; string? sr = null; Guid? rev = null; DateOnly date = default; bool reversed = false;
        await using (var r = await h.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return null;
            eid = r.GetGuid(0); number = r.GetString(1); date = DateOnly.FromDateTime(r.GetDateTime(2)); desc = r.GetString(3); st = r.GetString(4);
            sr = r.IsDBNull(5) ? null : r.GetString(5); rev = r.IsDBNull(6) ? null : r.GetGuid(6); reversed = r.GetBoolean(7);
        }
        await using var l = new NpgsqlCommand("""
            select l.line_no, l.account_code, a.name, l.debit, l.credit, l.description, l.foreign_currency, l.foreign_amount,
                   l.party_doc_type, l.party_doc_number, l.doc_type, l.doc_series, l.doc_number, l.issue_date, l.due_date
            from accounting.journal_lines l join accounting.accounts a on a.code = l.account_code where l.entry_id = @id order by l.line_no
            """, c, tx);
        l.Parameters.AddWithValue("id", id);
        var lines = new List<JournalLineDto>();
        await using (var r = await l.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                lines.Add(new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4),
                    r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetDecimal(7),
                    r.IsDBNull(10) ? null : new JournalDocument(r.IsDBNull(8) ? null : r.GetString(8), r.IsDBNull(9) ? null : r.GetString(9), r.GetString(10),
                        r.IsDBNull(11) ? null : r.GetString(11), r.IsDBNull(12) ? null : r.GetString(12),
                        r.IsDBNull(13) ? null : r.GetFieldValue<DateOnly>(13), r.IsDBNull(14) ? null : r.GetFieldValue<DateOnly>(14))));
        return new(eid, number, date, desc, st, sr, rev, reversed, lines.Sum(x => x.Debit), lines.Sum(x => x.Credit), lines);
    }

    /// <summary>Listado paginado por cursor (número de asiento descendente).</summary>
    public static async Task<IReadOnlyList<JournalEntrySummary>> ListAsync(NpgsqlConnection c, DateOnly? from, DateOnly? to, string? before, int take, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            select e.id, e.number, e.entry_date, e.description, e.source_type,
                   (select coalesce(sum(debit), 0) from accounting.journal_lines l where l.entry_id = e.id),
                   exists (select 1 from accounting.journal_entries r where r.reverses_id = e.id)
            from accounting.journal_entries e
            where (@f::date is null or e.entry_date >= @f::date) and (@t::date is null or e.entry_date <= @t::date)
              and (@b::text is null or e.number < @b::text)
            order by e.number desc limit @take
            """, c);
        cmd.Parameters.AddWithValue("f", (object?)from ?? DBNull.Value); cmd.Parameters.AddWithValue("t", (object?)to ?? DBNull.Value);
        cmd.Parameters.AddWithValue("b", (object?)before ?? DBNull.Value); cmd.Parameters.AddWithValue("take", Math.Clamp(take, 1, 200));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<JournalEntrySummary>();
        while (await r.ReadAsync(ct))
            list.Add(new(r.GetGuid(0), r.GetString(1), DateOnly.FromDateTime(r.GetDateTime(2)), r.GetString(3), r.GetString(4), r.GetDecimal(5), r.GetBoolean(6)));
        return list;
    }
}
