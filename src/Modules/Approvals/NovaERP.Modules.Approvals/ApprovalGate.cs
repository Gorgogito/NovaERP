using System.Text.Json;
using Npgsql;
using NovaERP.Modules.Approvals.Contracts;

namespace NovaERP.Modules.Approvals;

internal sealed class ApprovalGate : IApprovalGate
{
    public async Task<ApprovalOutcome> EvaluateAsync(NpgsqlConnection c, NpgsqlTransaction tx, ApprovalRequestDraft d, CancellationToken ct = default)
    {
        var hash = Rules.FactsHash(d.Facts);

        // Última solicitud del documento.
        string? status = null; string? oldHash = null; Guid? id = null;
        await using (var q = new NpgsqlCommand("select id, status, facts_hash from approvals.requests where document_type = @t and document_id = @d order by created_at desc limit 1", c, tx))
        {
            q.Parameters.AddWithValue("t", d.DocumentType); q.Parameters.AddWithValue("d", d.DocumentId);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct)) { id = r.GetGuid(0); status = r.GetString(1); oldHash = r.GetString(2); }
        }
        if (status == "pending") return new(ApprovalStates.Pending, id);
        if (status == "approved" && oldHash == hash) return new(ApprovalStates.Approved, id);

        // Plantillas activas del tipo cuyas condiciones se cumplen (todas aplican, en orden de creación).
        var matching = (await Store.TemplatesAsync(c, null, d.DocumentType, ct)).Where(t => t.IsActive && Rules.Matches(t.AmountMin, t.AmountMax, t.DiscountMin, d.Facts)).ToList();
        if (matching.Count == 0) return new(ApprovalStates.NotRequired, null);

        var requestId = Guid.NewGuid();
        // ON CONFLICT: si otra transacción creó a la vez la solicitud pendiente, esta espera su confirmación y se reutiliza la existente
        // (un error de clave única abortaría la transacción completa del documento).
        await using (var ins = new NpgsqlCommand("""
            insert into approvals.requests(id, document_type, document_id, document_number, requested_by, requested_by_name, facts, facts_hash, snapshot, status)
            values (@id, @t, @d, @n, @u, @un, @f, @h, @s, 'pending')
            on conflict (document_type, document_id) where status = 'pending' do nothing
            """, c, tx))
        {
            ins.Parameters.AddWithValue("id", requestId); ins.Parameters.AddWithValue("t", d.DocumentType); ins.Parameters.AddWithValue("d", d.DocumentId);
            ins.Parameters.AddWithValue("n", d.DocumentNumber); ins.Parameters.AddWithValue("u", (object?)d.RequestedBy ?? DBNull.Value); ins.Parameters.AddWithValue("un", (object?)d.RequestedByName ?? DBNull.Value);
            ins.Parameters.Add(Store.Jsonb("f", JsonSerializer.Serialize(d.Facts))); ins.Parameters.AddWithValue("h", hash); ins.Parameters.Add(Store.Jsonb("s", d.SnapshotJson));
            if (await ins.ExecuteNonQueryAsync(ct) == 0)
            {
                await using var q = new NpgsqlCommand("select id from approvals.requests where document_type = @t and document_id = @d and status = 'pending'", c, tx);
                q.Parameters.AddWithValue("t", d.DocumentType); q.Parameters.AddWithValue("d", d.DocumentId);
                return new(ApprovalStates.Pending, (Guid?)await q.ExecuteScalarAsync(ct));
            }
        }

        var seq = 0;
        foreach (var t in matching)
            foreach (var s in t.Stages.OrderBy(s => s.StageNo))
            {
                await using var st = new NpgsqlCommand("insert into approvals.request_stages(request_id, seq, template_name, approvers, required) values (@r, @q, @n, @a, @req)", c, tx);
                st.Parameters.AddWithValue("r", requestId); st.Parameters.AddWithValue("q", ++seq); st.Parameters.AddWithValue("n", t.Name);
                st.Parameters.AddWithValue("a", s.Approvers.ToArray()); st.Parameters.AddWithValue("req", s.Required);
                await st.ExecuteNonQueryAsync(ct);
            }
        return new(ApprovalStates.Pending, requestId);
    }

    public async Task CancelPendingAsync(NpgsqlConnection c, NpgsqlTransaction tx, string documentType, Guid documentId, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("update approvals.requests set status = 'cancelled', decided_at = now() where document_type = @t and document_id = @d and status = 'pending'", c, tx);
        cmd.Parameters.AddWithValue("t", documentType); cmd.Parameters.AddWithValue("d", documentId);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
