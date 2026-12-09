using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using NovaERP.Modules.Approvals.Contracts;

namespace NovaERP.Modules.Approvals;

internal static class Store
{
    private static string? S(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static decimal? D(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDecimal(i);

    // ---------- plantillas ----------
    public static async Task<IReadOnlyList<TemplateDto>> TemplatesAsync(NpgsqlConnection c, Guid? id, string? documentType, CancellationToken ct)
    {
        var list = new List<(Guid Id, string Type, string Name, bool Active, decimal? Min, decimal? Max, decimal? Disc)>();
        await using (var cmd = new NpgsqlCommand("select id, document_type, name, is_active, amount_min, amount_max, discount_min from approvals.templates where (@id::uuid is null or id = @id::uuid) and (@t::text is null or document_type = @t::text) order by created_at", c))
        {
            cmd.Parameters.AddWithValue("id", (object?)id ?? DBNull.Value); cmd.Parameters.AddWithValue("t", (object?)documentType ?? DBNull.Value);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add((r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), D(r, 4), D(r, 5), D(r, 6)));
        }
        var stages = new Dictionary<Guid, List<TemplateStageDto>>();
        await using (var cmd = new NpgsqlCommand("select template_id, stage_no, approvers, required from approvals.template_stages order by template_id, stage_no", c))
        {
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var tid = r.GetGuid(0);
                if (!stages.TryGetValue(tid, out var l)) stages[tid] = l = [];
                l.Add(new(r.GetInt32(1), r.GetFieldValue<string[]>(2), r.GetInt32(3)));
            }
        }
        return list.Select(t => new TemplateDto(t.Id, t.Type, t.Name, t.Active, t.Min, t.Max, t.Disc, stages.GetValueOrDefault(t.Id) ?? [])).ToList();
    }

    public static async Task SaveTemplateAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, SaveTemplateRequest r, bool isNew, CancellationToken ct)
    {
        var sql = isNew
            ? "insert into approvals.templates(id, document_type, name, is_active, amount_min, amount_max, discount_min) values (@id, @t, @n, @a, @min, @max, @d)"
            : "update approvals.templates set document_type=@t, name=@n, is_active=@a, amount_min=@min, amount_max=@max, discount_min=@d where id=@id";
        await using (var cmd = new NpgsqlCommand(sql, c, tx))
        {
            cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("t", r.DocumentType); cmd.Parameters.AddWithValue("n", r.Name.Trim()); cmd.Parameters.AddWithValue("a", r.IsActive);
            cmd.Parameters.AddWithValue("min", (object?)r.AmountMin ?? DBNull.Value); cmd.Parameters.AddWithValue("max", (object?)r.AmountMax ?? DBNull.Value); cmd.Parameters.AddWithValue("d", (object?)r.DiscountMin ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await using (var del = new NpgsqlCommand("delete from approvals.template_stages where template_id = @id", c, tx)) { del.Parameters.AddWithValue("id", id); await del.ExecuteNonQueryAsync(ct); }
        foreach (var s in r.Stages)
        {
            await using var ins = new NpgsqlCommand("insert into approvals.template_stages(template_id, stage_no, approvers, required) values (@t, @n, @a, @r)", c, tx);
            ins.Parameters.AddWithValue("t", id); ins.Parameters.AddWithValue("n", s.StageNo); ins.Parameters.AddWithValue("a", s.Approvers.ToArray()); ins.Parameters.AddWithValue("r", s.Required);
            await ins.ExecuteNonQueryAsync(ct);
        }
    }

    // ---------- solicitudes ----------
    private static RequestSummary ReadSummary(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetGuid(2), r.GetString(3), r.GetString(4), S(r, 5), r.GetFieldValue<DateTimeOffset>(6),
        JsonSerializer.Deserialize<Dictionary<string, decimal>>(r.GetString(7))!);
    private const string SCols = "id, document_type, document_id, document_number, status, requested_by_name, created_at, facts::text";

    public static async Task<RequestDetail?> DetailAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid id, CancellationToken ct)
    {
        RequestSummary sum; string? snapshot; DateTimeOffset? decided;
        await using (var cmd = new NpgsqlCommand($"select {SCols}, snapshot::text, decided_at from approvals.requests where id = @id", c, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            sum = ReadSummary(r); snapshot = S(r, 8); decided = r.IsDBNull(9) ? null : r.GetFieldValue<DateTimeOffset>(9);
        }
        var stageRows = new List<(int Seq, string Tpl, string[] Approvers, int Required)>();
        await using (var cmd = new NpgsqlCommand("select seq, template_name, approvers, required from approvals.request_stages where request_id = @id order by seq", c, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) stageRows.Add((r.GetInt32(0), r.GetString(1), r.GetFieldValue<string[]>(2), r.GetInt32(3)));
        }
        var decisions = new List<(int Seq, DecisionDto D)>();
        await using (var cmd = new NpgsqlCommand("select seq, username, decision, comment, at from approvals.decisions where request_id = @id order by id", c, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) decisions.Add((r.GetInt32(0), new(r.GetString(1), r.GetString(2), S(r, 3), r.GetFieldValue<DateTimeOffset>(4))));
        }
        var current = CurrentSeq(stageRows.Select(s => (s.Seq, s.Required)).ToList(), decisions.Select(d => (d.Seq, d.D.Decision)).ToList());
        var stages = stageRows.Select(s =>
        {
            var ds = decisions.Where(d => d.Seq == s.Seq).Select(d => d.D).ToList();
            var approvals = ds.Count(d => d.Decision == "approve");
            var status = ds.Any(d => d.Decision == "reject") ? "rejected" : approvals >= s.Required ? "approved" : s.Seq == current && sum.Status == "pending" ? "pending" : "waiting";
            return new RequestStageDto(s.Seq, s.Tpl, s.Approvers, s.Required, approvals, status, ds);
        }).ToList();
        return new(sum, stages, snapshot, decided);
    }

    /// <summary>Primera etapa que aún no reúne las aprobaciones requeridas (null si todas están completas).</summary>
    public static int? CurrentSeq(IReadOnlyList<(int Seq, int Required)> stages, IReadOnlyList<(int Seq, string Decision)> decisions)
    {
        foreach (var s in stages.OrderBy(x => x.Seq))
            if (decisions.Count(d => d.Seq == s.Seq && d.Decision == "approve") < s.Required) return s.Seq;
        return null;
    }

    public static async Task<IReadOnlyList<RequestSummary>> ListAsync(NpgsqlConnection c, string? status, string? documentType, Guid? requestedBy, int take, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"select {SCols} from approvals.requests where (@s::text is null or status = @s::text) and (@t::text is null or document_type = @t::text) and (@u::uuid is null or requested_by = @u::uuid) order by created_at desc limit @take", c);
        cmd.Parameters.AddWithValue("s", (object?)status ?? DBNull.Value); cmd.Parameters.AddWithValue("t", (object?)documentType ?? DBNull.Value);
        cmd.Parameters.AddWithValue("u", (object?)requestedBy ?? DBNull.Value); cmd.Parameters.AddWithValue("take", Math.Clamp(take, 1, 200));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<RequestSummary>();
        while (await r.ReadAsync(ct)) l.Add(ReadSummary(r));
        return l;
    }

    internal static NpgsqlParameter Jsonb(string name, string? json) => new(name, NpgsqlDbType.Jsonb) { Value = (object?)json ?? DBNull.Value };
}
