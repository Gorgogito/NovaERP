using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovaERP.Modules.EInvoicing.Contracts;

namespace NovaERP.Modules.EInvoicing;

/// <summary>Envíos agrupados (resumen diario): se generan, se firman, se envían (ticket) y se consulta su resultado.</summary>
internal sealed partial class ElectronicInvoicingService
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));   // hora de Perú

    private const string BatchCols = "b.id, b.kind, b.issue_date, b.seq, b.reference_date, b.status, b.ticket, b.response_code, b.response_description, b.environment, b.attempts, b.last_error, (select count(*) from einvoicing.batch_items i where i.batch_id = b.id)::int, b.created_at";

    private static BatchInfo ReadBatch(NpgsqlDataReader r)
    {
        string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        var kind = r.GetString(1);
        return new(r.GetGuid(0), kind, SummaryXmlBuilder.Code(kind, r.GetFieldValue<DateOnly>(2), r.GetInt32(3)), r.GetFieldValue<DateOnly>(4),
            r.GetString(5), S(6), S(7), S(8), S(9), r.GetInt32(10), S(11), r.GetInt32(12), r.GetFieldValue<DateTimeOffset>(13));
    }

    public async Task<IReadOnlyList<BatchInfo>> ListBatchesAsync(NpgsqlConnection c, int take, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"select {BatchCols} from einvoicing.batches b order by b.created_at desc limit @n", c);
        cmd.Parameters.AddWithValue("n", Math.Clamp(take, 1, 200));
        var list = new List<BatchInfo>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadBatch(r));
        return list;
    }

    public async Task<BatchInfo?> GetBatchAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"select {BatchCols} from einvoicing.batches b where b.id = @id", c);
        cmd.Parameters.AddWithValue("id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadBatch(r) : null;
    }

    private static async Task LockBatchesAsync(NpgsqlConnection c, NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("select pg_advisory_xact_lock(hashtext('einvoicing.batches'))", c, tx);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<Guid> InsertBatchAsync(NpgsqlConnection c, NpgsqlTransaction tx, string kind, DateOnly referenceDate, Func<string, XDocument> build,
        IReadOnlyList<(Guid DocumentId, int Condition, string? Reason)> items, Guid? userId, CancellationToken ct)
    {
        var today = Today;
        int seq;
        await using (var q = new NpgsqlCommand("select coalesce(max(seq), 0) + 1 from einvoicing.batches where kind = @k and issue_date = @d", c, tx))
        {
            q.Parameters.AddWithValue("k", kind); q.Parameters.AddWithValue("d", today);
            seq = (int)(await q.ExecuteScalarAsync(ct))!;
        }
        using var ms = new MemoryStream();
        build(SummaryXmlBuilder.Code(kind, today, seq)).Save(ms);
        var id = Guid.NewGuid();
        await using (var ins = new NpgsqlCommand("insert into einvoicing.batches(id, kind, issue_date, seq, reference_date, status, xml_unsigned, created_by) values (@id, @k, @d, @s, @rd, 'pending', @x, @u)", c, tx))
        {
            ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("k", kind); ins.Parameters.AddWithValue("d", today); ins.Parameters.AddWithValue("s", seq);
            ins.Parameters.AddWithValue("rd", referenceDate); ins.Parameters.AddWithValue("x", ms.ToArray()); ins.Parameters.AddWithValue("u", (object?)userId ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        for (var i = 0; i < items.Count; i++)
        {
            await using var cmd = new NpgsqlCommand("insert into einvoicing.batch_items(batch_id, line_no, document_id, condition, reason) values (@b, @n, @d, @c, @r)", c, tx);
            cmd.Parameters.AddWithValue("b", id); cmd.Parameters.AddWithValue("n", i + 1); cmd.Parameters.AddWithValue("d", items[i].DocumentId);
            cmd.Parameters.AddWithValue("c", items[i].Condition); cmd.Parameters.AddWithValue("r", (object?)items[i].Reason ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        return id;
    }

    private static EInvoiceParty PartyOf(IssuerDto i) => new("6", i.Ruc, i.LegalName, i.TradeName, i.Address);

    /// <summary>
    /// Genera los resúmenes diarios (bloques de 500) con las boletas y notas pendientes emitidas en la fecha dada y que no estén ya en un envío en curso.
    /// </summary>
    public async Task<(IReadOnlyList<Guid> Batches, string? Error)> CreateSummariesAsync(NpgsqlConnection c, DateOnly date, Guid? userId, CancellationToken ct)
    {
        if (date > Today) return ([], "La fecha de los comprobantes no puede ser futura.");
        await using var tx = await c.BeginTransactionAsync(ct);
        await LockBatchesAsync(c, tx, ct);
        var issuer = await IssuerAsync(c, tx, ct);
        if (issuer is null) return ([], "Faltan los datos del emisor.");

        var docs = new List<(Guid Id, SummaryLine Line)>();
        await using (var q = new NpgsqlCommand("""
            select d.id, d.doc_type_code, d.series, d.number, d.summary_data::text
            from einvoicing.documents d
            where d.delivery = 'summary' and d.status = 'pending' and d.issue_date = @d
              and not exists (select 1 from einvoicing.batch_items i join einvoicing.batches b on b.id = i.batch_id
                              where i.document_id = d.id and b.status in ('pending', 'sent', 'send_error'))
            order by d.doc_type_code, d.series, d.number
            """, c, tx))
        {
            q.Parameters.AddWithValue("d", date);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                docs.Add((r.GetGuid(0), new(r.GetString(1), $"{r.GetString(2)}-{r.GetInt64(3):00000000}", 1,
                    System.Text.Json.JsonSerializer.Deserialize<SummaryData>(r.GetString(4), Json)!)));
        }
        var ids = new List<Guid>();
        foreach (var block in docs.Chunk(SummaryXmlBuilder.MaxLines))
            ids.Add(await InsertBatchAsync(c, tx, BatchKinds.Summary, date,
                code => SummaryXmlBuilder.DailySummary(code, date, Today, PartyOf(issuer), block.Select(x => x.Line).ToList()),
                block.Select(x => (x.Id, 1, (string?)null)).ToList(), userId, ct));
        await tx.CommitAsync(ct);
        return (ids, null);
    }

    private static async Task ReleaseBatch(NpgsqlConnection c, Guid id, string? error, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("update einvoicing.batches set sending_since = null, last_error = @e where id = @id", c);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("e", (object?)error ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Avanza un envío: firma (si falta), lo envía (si no tiene ticket) y consulta el resultado. Idempotente y seguro de repetir.
    /// Nunca lanza por fallas del OSE: quedan en el estado del envío.
    /// </summary>
    public async Task<BatchInfo?> ProcessBatchAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        string kind; DateOnly issueDate; int seq; byte[] unsigned; byte[]? signed; string? ticket;
        await using (var claim = new NpgsqlCommand("""
            update einvoicing.batches set sending_since = now()
            where id = @id and status in ('pending', 'sent', 'send_error') and (sending_since is null or sending_since < now() - @t)
            returning kind, issue_date, seq, xml_unsigned, xml_signed, ticket
            """, c))
        {
            claim.Parameters.AddWithValue("id", id); claim.Parameters.AddWithValue("t", ClaimTimeout);
            await using var r = await claim.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) { await r.CloseAsync(); return await GetBatchAsync(c, id, ct); }
            kind = r.GetString(0); issueDate = r.GetFieldValue<DateOnly>(1); seq = r.GetInt32(2); unsigned = r.GetFieldValue<byte[]>(3);
            signed = r.IsDBNull(4) ? null : r.GetFieldValue<byte[]>(4); ticket = r.IsDBNull(5) ? null : r.GetString(5);
        }

        try
        {
            var gateway = sp.GetService<IOseGateway>();
            var issuer = await IssuerAsync(c, null, ct);
            if (gateway is null) { await ReleaseBatch(c, id, "No hay un OSE configurado (Ose:Mode).", ct); return await GetBatchAsync(c, id, ct); }

            if (ticket is null)
            {
                if (signed is null)
                {
                    var cert = issuer is null ? null : certificates.Get(issuer.Ruc);
                    if (cert is null) { await ReleaseBatch(c, id, "No hay certificado digital configurado para firmar.", ct); return await GetBatchAsync(c, id, ct); }
                    signed = XmlSigner.Sign(XDocument.Load(new MemoryStream(unsigned)), cert);
                    await using var save = new NpgsqlCommand("update einvoicing.batches set xml_signed = @x where id = @id and xml_signed is null", c);
                    save.Parameters.AddWithValue("x", signed); save.Parameters.AddWithValue("id", id);
                    await save.ExecuteNonQueryAsync(ct);
                }
                var baseName = $"{issuer!.Ruc}-{SummaryXmlBuilder.Code(kind, issueDate, seq)}";
                OseTicket sent;
                try { sent = await gateway.SendSummaryAsync(FileNames.Zip(baseName), Packaging.Zip(FileNames.Xml(baseName), signed), ct); }
                catch (Exception e) when (IsTransport(e)) { sent = new(false, null, "Error de comunicación con el OSE: " + e.GetType().Name); }
                if (sent.Ticket is null)
                {
                    await using var fail = new NpgsqlCommand("update einvoicing.batches set status = 'send_error', attempts = attempts + 1, last_attempt_at = now(), last_error = @e, sending_since = null where id = @id", c);
                    fail.Parameters.AddWithValue("id", id); fail.Parameters.AddWithValue("e", sent.TransportError ?? "El OSE no devolvió un ticket.");
                    await fail.ExecuteNonQueryAsync(ct);
                    return await GetBatchAsync(c, id, ct);
                }
                ticket = sent.Ticket;
                await using var ok = new NpgsqlCommand("update einvoicing.batches set status = 'sent', ticket = @t, attempts = attempts + 1, last_attempt_at = now(), last_error = null where id = @id", c);
                ok.Parameters.AddWithValue("id", id); ok.Parameters.AddWithValue("t", ticket);
                await ok.ExecuteNonQueryAsync(ct);
            }

            OseStatus status;
            try { status = await gateway.GetStatusAsync(ticket, ct); }
            catch (Exception e) when (IsTransport(e)) { status = new(false, null, null, "Error de comunicación con el OSE: " + e.GetType().Name); }
            var cdr = status is { Delivered: true, ReceiptZip: not null, StatusCode: "0" or "99" } ? CdrReader.Parse(status.ReceiptZip) : null;
            if (cdr is null)
            {
                var why = !status.Delivered ? status.TransportError ?? "El OSE no respondió." : status.StatusCode == "98" ? "El OSE todavía está procesando el envío." : "El OSE respondió sin una constancia legible.";
                await ReleaseBatch(c, id, why, ct);
                return await GetBatchAsync(c, id, ct);
            }
            await ApplyResultAsync(c, id, cdr, status.ReceiptZip!, ct);
        }
        catch
        {
            await ReleaseBatch(c, id, "Error interno al procesar el envío; se reintentará.", CancellationToken.None);
            throw;
        }
        return await GetBatchAsync(c, id, ct);
    }

    /// <summary>Registra la constancia del envío y su efecto sobre los comprobantes, en una sola transacción.</summary>
    private static async Task ApplyResultAsync(NpgsqlConnection c, Guid id, ReceiptInfo cdr, byte[] receipt, CancellationToken ct)
    {
        await using var tx = await c.BeginTransactionAsync(ct);
        var accepted = cdr.Accepted;
        await using (var upd = new NpgsqlCommand("update einvoicing.batches set status = @s, cdr = @cdr, response_code = @rc, response_description = @rd, environment = @env, last_error = null, sending_since = null where id = @id", c, tx))
        {
            upd.Parameters.AddWithValue("s", accepted ? BatchStatuses.Accepted : BatchStatuses.Rejected); upd.Parameters.AddWithValue("cdr", receipt);
            upd.Parameters.AddWithValue("rc", cdr.ResponseCode); upd.Parameters.AddWithValue("rd", cdr.Description);
            upd.Parameters.AddWithValue("env", (object?)cdr.Environment ?? DBNull.Value); upd.Parameters.AddWithValue("id", id);
            await upd.ExecuteNonQueryAsync(ct);
        }
        // Un resumen rechazado no rechaza las boletas: quedan pendientes y pueden ir en un resumen nuevo.
        var sql = accepted
            ? """
              update einvoicing.documents d set status = 'accepted', response_code = @rc, response_description = @rd, environment = @env, last_error = null,
                  attempts = attempts + 1, last_attempt_at = now(), accepted_at = now()
              from einvoicing.batch_items i where i.batch_id = @id and i.document_id = d.id and i.condition = 1 and d.status = 'pending'
              """
            : """
              update einvoicing.documents d set last_error = 'El envío fue rechazado: ' || @rc || ' ' || @rd, environment = coalesce(@env, environment), attempts = attempts + 1, last_attempt_at = now()
              from einvoicing.batch_items i where i.batch_id = @id and i.document_id = d.id and i.condition = 1 and d.status = 'pending'
              """;
        await using (var docs = new NpgsqlCommand(sql, c, tx))
        {
            docs.Parameters.AddWithValue("id", id); docs.Parameters.AddWithValue("rc", cdr.ResponseCode); docs.Parameters.AddWithValue("rd", cdr.Description);
            docs.Parameters.AddWithValue("env", (object?)cdr.Environment ?? DBNull.Value);
            await docs.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }
}
