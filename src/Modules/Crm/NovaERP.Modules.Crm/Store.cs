using Npgsql;
using NovaERP.Modules.Crm.Contracts;

namespace NovaERP.Modules.Crm;

internal static class Store
{
    private static string? S(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static string StatusOf(bool won, bool lost) => won ? "won" : lost ? "lost" : "open";
    private static object Db(object? v) => v ?? DBNull.Value;

    public static async Task<IReadOnlyList<StageDto>> StagesAsync(NpgsqlConnection c, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("select code, name, position, probability, is_won, is_lost from crm.stages order by position", c);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<StageDto>();
        while (await r.ReadAsync(ct)) l.Add(new(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetBoolean(4), r.GetBoolean(5)));
        return l;
    }

    public static async Task<StageDto?> StageAsync(NpgsqlConnection c, NpgsqlTransaction? tx, string code, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("select code, name, position, probability, is_won, is_lost from crm.stages where code = @c", c, tx);
        cmd.Parameters.AddWithValue("c", code);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetBoolean(4), r.GetBoolean(5)) : null;
    }

    private const string OCols = """
        o.id, o.number, o.title, o.partner_id, o.prospect_name, o.contact_name, o.contact_email, o.contact_phone, o.stage_code, s.name, s.probability, s.is_won, s.is_lost,
        o.amount, o.currency_code, o.expected_close, o.owner_user_id, o.source, o.notes, o.lost_reason, o.created_at, o.closed_at
        """;

    public static async Task<OpportunityDto?> GetAsync(NpgsqlConnection c, Guid id, NpgsqlTransaction? tx, CancellationToken ct)
    {
        OpportunityDto? o;
        await using (var cmd = new NpgsqlCommand($"select {OCols} from crm.opportunities o join crm.stages s on s.code = o.stage_code where o.id = @id", c, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            o = new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetGuid(3), S(r, 4) ?? "", S(r, 5), S(r, 6), S(r, 7), r.GetString(8), r.GetString(9),
                r.GetInt32(10), StatusOf(r.GetBoolean(11), r.GetBoolean(12)), r.GetDecimal(13), r.GetString(14),
                r.IsDBNull(15) ? null : DateOnly.FromDateTime(r.GetDateTime(15)), r.IsDBNull(16) ? null : r.GetGuid(16), S(r, 17), S(r, 18), S(r, 19),
                r.GetFieldValue<DateTimeOffset>(20), r.IsDBNull(21) ? null : r.GetFieldValue<DateTimeOffset>(21), [], []);
        }
        var hist = new List<HistoryDto>();
        await using (var cmd = new NpgsqlCommand("select from_stage, to_stage, username, at, note from crm.opportunity_history where opportunity_id = @id order by id", c, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) hist.Add(new(S(r, 0), r.GetString(1), S(r, 2), r.GetFieldValue<DateTimeOffset>(3), S(r, 4)));
        }
        var acts = new List<ActivityDto>();
        await using (var cmd = new NpgsqlCommand("select id, kind, subject, due_at, done_at, notes from crm.activities where opportunity_id = @id order by coalesce(due_at, created_at)", c, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) acts.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetFieldValue<DateTimeOffset>(3), r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4), S(r, 5)));
        }
        return o with { History = hist, Activities = acts };
    }

    public static async Task<IReadOnlyList<OpportunitySummary>> ListAsync(NpgsqlConnection c, string? q, string? stage, string? status, Guid? owner, string? before, int take, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            select o.id, o.number, o.title, coalesce(o.prospect_name, ''), o.stage_code, case when s.is_won then 'won' when s.is_lost then 'lost' else 'open' end,
                   o.amount, o.currency_code, o.expected_close
            from crm.opportunities o join crm.stages s on s.code = o.stage_code
            where (@q::text is null or lower(o.title) like '%' || lower(@q::text) || '%' or lower(coalesce(o.prospect_name, '')) like '%' || lower(@q::text) || '%' or o.number like upper(@q::text) || '%')
              and (@st::text is null or o.stage_code = @st::text)
              and (@status::text is null or (@status::text = 'won' and s.is_won) or (@status::text = 'lost' and s.is_lost) or (@status::text = 'open' and not s.is_won and not s.is_lost))
              and (@ow::uuid is null or o.owner_user_id = @ow::uuid) and (@b::text is null or o.number < @b::text)
            order by o.number desc limit @take
            """, c);
        cmd.Parameters.AddWithValue("q", Db(Escape(q))); cmd.Parameters.AddWithValue("st", Db(stage)); cmd.Parameters.AddWithValue("status", Db(status));
        cmd.Parameters.AddWithValue("ow", Db(owner)); cmd.Parameters.AddWithValue("b", Db(before)); cmd.Parameters.AddWithValue("take", Math.Clamp(take, 1, 200));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<OpportunitySummary>();
        while (await r.ReadAsync(ct)) l.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetDecimal(6), r.GetString(7),
            r.IsDBNull(8) ? null : DateOnly.FromDateTime(r.GetDateTime(8))));
        return l;
    }

    private static string? Escape(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public static async Task InsertAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, string number, SaveOpportunityRequest r, string displayName, Guid? owner, string? username, CancellationToken ct)
    {
        await using (var cmd = new NpgsqlCommand("""
            insert into crm.opportunities(id, number, title, partner_id, prospect_name, contact_name, contact_email, contact_phone, stage_code, amount, currency_code, expected_close, owner_user_id, source, notes)
            values (@id, @n, @t, @p, @pn, @cn, @ce, @cp, 'new', @a, @cc, @ec, @ow, @so, @no)
            """, c, tx))
        {
            cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("n", number); Fill(cmd, r, displayName, owner);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await History(c, tx, id, null, "new", username, null, ct);
    }

    private static void Fill(NpgsqlCommand cmd, SaveOpportunityRequest r, string displayName, Guid? owner)
    {
        cmd.Parameters.AddWithValue("t", r.Title.Trim()); cmd.Parameters.AddWithValue("p", Db(r.PartnerId)); cmd.Parameters.AddWithValue("pn", displayName);
        cmd.Parameters.AddWithValue("cn", Db(r.ContactName?.Trim())); cmd.Parameters.AddWithValue("ce", Db(r.ContactEmail?.Trim())); cmd.Parameters.AddWithValue("cp", Db(r.ContactPhone?.Trim()));
        cmd.Parameters.AddWithValue("a", r.Amount); cmd.Parameters.AddWithValue("cc", r.CurrencyCode ?? "PEN"); cmd.Parameters.AddWithValue("ec", Db(r.ExpectedClose));
        cmd.Parameters.AddWithValue("ow", Db(owner)); cmd.Parameters.AddWithValue("so", Db(r.Source?.Trim())); cmd.Parameters.AddWithValue("no", Db(r.Notes?.Trim()));
    }

    public static async Task<bool> UpdateAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, SaveOpportunityRequest r, string displayName, Guid? owner, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            update crm.opportunities set title=@t, partner_id=@p, prospect_name=@pn, contact_name=@cn, contact_email=@ce, contact_phone=@cp, amount=@a,
                currency_code=@cc, expected_close=@ec, owner_user_id=@ow, source=@so, notes=@no where id=@id
            """, c, tx);
        cmd.Parameters.AddWithValue("id", id); Fill(cmd, r, displayName, owner);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Bloquea la fila y devuelve su etapa actual (null si no existe).</summary>
    public static async Task<string?> LockStageAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("select stage_code from crm.opportunities where id = @id for update", c, tx);
        cmd.Parameters.AddWithValue("id", id);
        return (string?)await cmd.ExecuteScalarAsync(ct);
    }

    public static async Task MoveAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, string from, StageDto to, string? lostReason, string? username, CancellationToken ct)
    {
        var closed = to.IsWon || to.IsLost;
        await using (var cmd = new NpgsqlCommand("update crm.opportunities set stage_code = @s, closed_at = case when @cl then now() end, lost_reason = case when @lost then @lr end where id = @id", c, tx))
        {
            cmd.Parameters.AddWithValue("s", to.Code); cmd.Parameters.AddWithValue("cl", closed); cmd.Parameters.AddWithValue("lost", to.IsLost);
            cmd.Parameters.AddWithValue("lr", Db(lostReason?.Trim())); cmd.Parameters.AddWithValue("id", id);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await History(c, tx, id, from, to.Code, username, to.IsLost ? lostReason?.Trim() : null, ct);
    }

    private static async Task History(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, string? from, string to, string? username, string? note, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("insert into crm.opportunity_history(opportunity_id, from_stage, to_stage, username, note) values (@o, @f, @t, @u, @n)", c, tx);
        cmd.Parameters.AddWithValue("o", id); cmd.Parameters.AddWithValue("f", Db(from)); cmd.Parameters.AddWithValue("t", to);
        cmd.Parameters.AddWithValue("u", Db(username)); cmd.Parameters.AddWithValue("n", Db(note));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task<bool> AddActivityAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid opportunityId, SaveActivityRequest r, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("insert into crm.activities(id, opportunity_id, kind, subject, due_at, notes) select @id, @o, @k, @s, @d, @n where exists (select 1 from crm.opportunities where id = @o)", c, tx);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid()); cmd.Parameters.AddWithValue("o", opportunityId); cmd.Parameters.AddWithValue("k", r.Kind);
        cmd.Parameters.AddWithValue("s", r.Subject.Trim()); cmd.Parameters.AddWithValue("d", Db(r.DueAt)); cmd.Parameters.AddWithValue("n", Db(r.Notes?.Trim()));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Marca la actividad como hecha. Devuelve false si no existe; ya hecha no cambia su fecha.</summary>
    public static async Task<bool> CompleteActivityAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid opportunityId, Guid activityId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("update crm.activities set done_at = coalesce(done_at, now()) where id = @a and opportunity_id = @o", c, tx);
        cmd.Parameters.AddWithValue("a", activityId); cmd.Parameters.AddWithValue("o", opportunityId);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public static async Task<IReadOnlyList<PipelineRow>> PipelineAsync(NpgsqlConnection c, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            select s.code, s.name, s.probability, count(o.id), coalesce(sum(o.amount), 0), coalesce(sum(o.amount * s.probability / 100.0), 0)
            from crm.stages s left join crm.opportunities o on o.stage_code = s.code
            group by s.code, s.name, s.probability, s.position order by s.position
            """, c);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<PipelineRow>();
        while (await r.ReadAsync(ct)) l.Add(new(r.GetString(0), r.GetString(1), r.GetInt32(2), (int)r.GetInt64(3), r.GetDecimal(4), decimal.Round(r.GetDecimal(5), 2)));
        return l;
    }
}
