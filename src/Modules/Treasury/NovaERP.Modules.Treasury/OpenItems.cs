using Npgsql;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Treasury;

internal sealed class OpenItems : IOpenItems
{
    public async Task AddAsync(NpgsqlConnection c, NpgsqlTransaction tx, OpenItemDraft i, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("""
            insert into treasury.open_items(id, source_id, kind, partner_id, partner_name, doc_type, number, issue_date, due_date, amount, account_code, party_doc_type, party_doc_number, withholding_rate, withholding_account, detraction_amount, perception_amount, currency_code, exchange_rate)
            values (@id, @s, @k, @p, @pn, @dt, @n, @d, @due, @a, @acc, @pt, @pd, @wr, @wa, @det, @per, @cur, @xr)
            """, c, tx);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid()); cmd.Parameters.AddWithValue("s", i.SourceId); cmd.Parameters.AddWithValue("k", i.Kind);
        cmd.Parameters.AddWithValue("p", i.PartnerId); cmd.Parameters.AddWithValue("pn", i.PartnerName); cmd.Parameters.AddWithValue("dt", i.DocType);
        cmd.Parameters.AddWithValue("n", i.Number); cmd.Parameters.AddWithValue("d", i.IssueDate); cmd.Parameters.AddWithValue("due", i.DueDate);
        cmd.Parameters.AddWithValue("a", i.Amount); cmd.Parameters.AddWithValue("acc", i.AccountCode);
        cmd.Parameters.AddWithValue("pt", (object?)i.PartyDocType ?? DBNull.Value); cmd.Parameters.AddWithValue("pd", (object?)i.PartyDocNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("cur", i.Currency); cmd.Parameters.AddWithValue("xr", i.Rate);
        cmd.Parameters.AddWithValue("per", i.PerceptionAmount); cmd.Parameters.AddWithValue("det", i.DetractionAmount); cmd.Parameters.AddWithValue("wr", i.WithholdingRate); cmd.Parameters.AddWithValue("wa", (object?)i.WithholdingAccount ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task AdjustAsync(NpgsqlConnection c, NpgsqlTransaction tx, AdjustmentDraft a, CancellationToken ct = default)
    {
        // Sin documento de destino (emitido antes de existir este registro) no hay saldo que ajustar.
        await using var cmd = new NpgsqlCommand("""
            insert into treasury.adjustments(source_id, open_item_id, doc_type, number, date, amount)
            select @s, id, @dt, @n, @d, @a from treasury.open_items where source_id = @t
            """, c, tx);
        cmd.Parameters.AddWithValue("s", a.SourceId); cmd.Parameters.AddWithValue("t", a.TargetSourceId); cmd.Parameters.AddWithValue("dt", a.DocType);
        cmd.Parameters.AddWithValue("n", a.Number); cmd.Parameters.AddWithValue("d", a.Date); cmd.Parameters.AddWithValue("a", a.Amount);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task ReplaceAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, DocumentReplacement r, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("""
            update treasury.open_items set source_id = @new, doc_type = @dt, number = @n, issue_date = @d, due_date = coalesce(@due, due_date),
                   partner_name = @pn, party_doc_type = @pt, party_doc_number = @pd, on_hold = false where source_id = @s and cancelled_at is null;
            update treasury.adjustments set source_id = @new, doc_type = @dt, number = @n, date = @d where source_id = @s and cancelled_at is null;
            """, c, tx);
        cmd.Parameters.AddWithValue("s", sourceId); cmd.Parameters.AddWithValue("new", r.SourceId); cmd.Parameters.AddWithValue("dt", r.DocType); cmd.Parameters.AddWithValue("n", r.Number);
        cmd.Parameters.AddWithValue("d", r.IssueDate); cmd.Parameters.Add(new NpgsqlParameter("due", NpgsqlTypes.NpgsqlDbType.Date) { Value = (object?)r.DueDate ?? DBNull.Value });
        cmd.Parameters.AddWithValue("pn", r.PartyName); cmd.Parameters.AddWithValue("pt", (object?)r.PartyDocType ?? DBNull.Value); cmd.Parameters.AddWithValue("pd", (object?)r.PartyDocNumber ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task CancelAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("""
            update treasury.open_items set cancelled_at = now(), on_hold = false where source_id = @s and cancelled_at is null;
            update treasury.adjustments set cancelled_at = now() where source_id = @s and cancelled_at is null;
            """, c, tx);
        cmd.Parameters.AddWithValue("s", sourceId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<decimal> AppliedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default)
    {
        // Se bloquea el documento: mientras dure la transacción nadie registra un cobro o pago contra él.
        await using (var lk = new NpgsqlCommand("select 1 from treasury.open_items where source_id = @s for update", c, tx))
        { lk.Parameters.AddWithValue("s", sourceId); await lk.ExecuteNonQueryAsync(ct); }
        await using var cmd = new NpgsqlCommand("select coalesce(sum(applied), 0) from treasury.balances where source_id = @s", c, tx);
        cmd.Parameters.AddWithValue("s", sourceId);
        return (decimal)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<decimal?> BalanceAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default)
    {
        await AppliedAsync(c, tx, sourceId, ct);                                            // bloquea el documento
        await using var cmd = new NpgsqlCommand("select balance from treasury.balances where source_id = @s", c, tx);
        cmd.Parameters.AddWithValue("s", sourceId);
        return await cmd.ExecuteScalarAsync(ct) is decimal balance ? balance : null;
    }

    public async Task SetHoldAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, bool hold, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("update treasury.open_items set on_hold = @h where source_id = @s", c, tx);
        cmd.Parameters.AddWithValue("s", sourceId); cmd.Parameters.AddWithValue("h", hold);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
