using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Accounting.Journal;

internal sealed class JournalService(INumberSeries numbering) : IJournalPosting
{
    public const string SeriesType = "accounting.journal", SeriesCode = "AS";

    public Task<PostResult> PostAsync(NpgsqlConnection c, NpgsqlTransaction tx, JournalEntryDraft draft, Guid? userId, CancellationToken ct = default)
        => InsertAsync(c, tx, draft, userId, reversesId: null, ct);

    public async Task<PostResult> InsertAsync(NpgsqlConnection c, NpgsqlTransaction tx, JournalEntryDraft draft, Guid? userId, Guid? reversesId, CancellationToken ct)
    {
        var errors = JournalValidator.Validate(draft);
        if (errors.Count > 0) return new(null, string.Join(" ", errors));

        // Periodo: se crea abierto la primera vez; 'for share' impide que se cierre mientras registramos.
        await using (var ins = new NpgsqlCommand("insert into accounting.periods(year, month) values (@y, @m) on conflict do nothing", c, tx))
        {
            ins.Parameters.AddWithValue("y", draft.Date.Year); ins.Parameters.AddWithValue("m", draft.Date.Month);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await using (var st = new NpgsqlCommand("select status from accounting.periods where year = @y and month = @m for share", c, tx))
        {
            st.Parameters.AddWithValue("y", draft.Date.Year); st.Parameters.AddWithValue("m", draft.Date.Month);
            if ((string?)await st.ExecuteScalarAsync(ct) != "open") return new(null, $"El periodo {draft.Date.Year}-{draft.Date.Month:00} está cerrado.");
        }

        // Cuentas: deben existir, ser de detalle y estar activas (un contra-asiento tolera cuentas ya inactivas).
        var codes = draft.Lines.Select(l => l.AccountCode.Trim()).Distinct().ToArray();
        await using (var q = new NpgsqlCommand("select code from accounting.accounts where code = any(@c) and is_posting and (is_active or @rev)", c, tx))
        {
            q.Parameters.AddWithValue("c", codes); q.Parameters.AddWithValue("rev", reversesId is not null);
            var ok = new HashSet<string>();
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) ok.Add(r.GetString(0));
            var bad = codes.Where(x => !ok.Contains(x)).ToList();
            if (bad.Count > 0) return new(null, $"Cuentas inexistentes, inactivas o que no admiten asientos: {string.Join(", ", bad)}.");
        }

        await numbering.EnsureAsync(c, tx, SeriesType, SeriesCode, ct);
        var number = await numbering.NextAsync(c, tx, SeriesType, SeriesCode, ct);
        var id = Guid.NewGuid();

        await using (var e = new NpgsqlCommand("""
            insert into accounting.journal_entries(id, number, entry_date, year, month, description, source_type, source_ref, reverses_id, created_by, kind)
            values (@id, @n, @d, @y, @m, @desc, @st, @sr, @rev, @u, @k)
            """, c, tx))
        {
            e.Parameters.AddWithValue("id", id); e.Parameters.AddWithValue("n", number.Formatted); e.Parameters.AddWithValue("d", draft.Date);
            e.Parameters.AddWithValue("y", draft.Date.Year); e.Parameters.AddWithValue("m", draft.Date.Month);
            e.Parameters.AddWithValue("desc", draft.Description.Trim()); e.Parameters.AddWithValue("st", draft.SourceType);
            e.Parameters.AddWithValue("sr", (object?)draft.SourceRef ?? DBNull.Value);
            e.Parameters.AddWithValue("rev", (object?)reversesId ?? DBNull.Value); e.Parameters.AddWithValue("u", (object?)userId ?? DBNull.Value); e.Parameters.AddWithValue("k", draft.Kind);
            await e.ExecuteNonQueryAsync(ct);
        }

        var no = 0;
        foreach (var l in draft.Lines)
        {
            await using var cmd = new NpgsqlCommand("""
                insert into accounting.journal_lines(entry_id, line_no, account_code, debit, credit, description, foreign_currency, foreign_amount,
                                                     party_doc_type, party_doc_number, doc_type, doc_series, doc_number, issue_date, due_date)
                values (@e, @n, @a, @d, @c, @desc, @fc, @fa, @pt, @pn, @dt, @ds, @dn, @di, @du)
                """, c, tx);
            cmd.Parameters.AddWithValue("e", id); cmd.Parameters.AddWithValue("n", ++no); cmd.Parameters.AddWithValue("a", l.AccountCode.Trim());
            cmd.Parameters.AddWithValue("d", l.Debit); cmd.Parameters.AddWithValue("c", l.Credit);
            cmd.Parameters.AddWithValue("desc", (object?)l.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("fc", (object?)l.ForeignCurrency ?? DBNull.Value); cmd.Parameters.AddWithValue("fa", (object?)l.ForeignAmount ?? DBNull.Value);
            var doc = l.Document ?? draft.Document;
            object Value(object? v) => v ?? DBNull.Value;
            cmd.Parameters.AddWithValue("pt", Value(doc?.PartyDocType)); cmd.Parameters.AddWithValue("pn", Value(doc?.PartyDocNumber));
            cmd.Parameters.AddWithValue("dt", Value(doc?.DocType)); cmd.Parameters.AddWithValue("ds", Value(doc?.Series)); cmd.Parameters.AddWithValue("dn", Value(doc?.Number));
            cmd.Parameters.AddWithValue("di", Value(doc?.IssueDate)); cmd.Parameters.AddWithValue("du", Value(doc?.DueDate));
            await cmd.ExecuteNonQueryAsync(ct);
        }
        return new(new PostedEntry(id, number.Formatted), null);
    }

    async Task<PostResult> IJournalPosting.ReverseAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid entryId, DateOnly date, string? reason, Guid? userId, CancellationToken ct)
    {
        var (result, message, status) = await ReverseAsync(c, tx, entryId, date, reason, userId, ct);
        return result is { Ok: true } ? result : new(null, status == 404 ? "El asiento no existe." : message ?? "No se pudo revertir el asiento.");
    }

    public async Task<PostResult> RepeatAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid entryId, EntryRepeat repeat, Guid? userId, CancellationToken ct = default)
    {
        if (await JournalQueries.GetAsync(c, entryId, tx, ct) is not { } original) return new(null, "El asiento no existe.");
        var lines = original.Lines.Select(l => new JournalLineDraft(l.AccountCode, l.Debit, l.Credit, l.Description?.Replace(repeat.OldNumber, repeat.SourceRef), l.ForeignCurrency, l.ForeignAmount)).ToList();
        return await InsertAsync(c, tx, new(repeat.Date, repeat.Description, original.SourceType, repeat.SourceRef, lines, repeat.Document), userId, reversesId: null, ct);
    }

    /// <summary>Contra-asiento: mismas líneas con debe y haber invertidos.</summary>
    public async Task<(PostResult? Result, string? NotFoundOrConflict, int Status)> ReverseAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid entryId,
        DateOnly date, string? reason, Guid? userId, CancellationToken ct)
    {
        var original = await JournalQueries.GetAsync(c, entryId, tx, ct);
        if (original is null) return (null, null, 404);
        if (original.ReversesId is not null) return (null, "Un contra-asiento no se puede revertir.", 409);
        if (original.IsReversed) return (null, "El asiento ya fue revertido.", 409);

        var lines = original.Lines.Select(l => new JournalLineDraft(l.AccountCode, l.Credit, l.Debit, l.Description, l.ForeignCurrency, l.ForeignAmount, l.Document)).ToList();
        var text = $"Reversa de {original.Number}" + (string.IsNullOrWhiteSpace(reason) ? "" : $": {reason.Trim()}");
        var draft = new JournalEntryDraft(date, text.Length > 500 ? text[..500] : text, "reversal", original.Number, lines);
        try
        {
            var res = await InsertAsync(c, tx, draft, userId, entryId, ct);
            return res.Ok ? (res, null, 201) : (res, res.Error, 400);
        }
        catch (PostgresException e) when (e.SqlState == "23505") { return (null, "El asiento ya fue revertido.", 409); }
    }
}
