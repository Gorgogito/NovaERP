using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovaERP.Modules.EInvoicing.Contracts;

namespace NovaERP.Modules.EInvoicing;

internal sealed partial class ElectronicInvoicingService(IServiceProvider sp, ICertificateProvider certificates) : IElectronicInvoicing
{
    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web);
    private static bool IsTransport(Exception e) => e is HttpRequestException or TaskCanceledException or IOException or TimeoutException;
    private static readonly TimeSpan ClaimTimeout = TimeSpan.FromMinutes(2);

    public static async Task<IssuerDto?> IssuerAsync(NpgsqlConnection c, NpgsqlTransaction? tx, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("select ruc, legal_name, trade_name, address, detraction_account from einvoicing.issuer where id = 1", c, tx);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)) : null;
    }

    public async Task<bool> IssuerConfiguredAsync(NpgsqlConnection c, CancellationToken ct = default) => await IssuerAsync(c, null, ct) is not null;

    public async Task<PrepareResult> PrepareAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, EInvoiceRequest r, CancellationToken ct = default)
    {
        var issuer = await IssuerAsync(c, tx, ct);
        if (issuer is null) return new(null, "Faltan los datos del emisor (RUC y razón social) de facturación electrónica.");
        if (r.Detraction is not null && string.IsNullOrWhiteSpace(issuer.DetractionAccount))
            return new(null, "Registre la cuenta de detracciones del Banco de la Nación en los datos del emisor.");
        var data = new EInvoiceData(r.DocTypeCode, r.Series, r.Number, r.IssueDate, r.IssueTime, r.DueDate, r.Currency, r.OperationType,
            new("6", issuer.Ruc, issuer.LegalName, issuer.TradeName, issuer.Address), r.Customer, r.IgvRate, r.Taxable, r.Exempt, r.Unaffected, r.Igv, r.Total, r.OnCredit, r.Lines, r.Reference,
            r.Detraction is { } det ? det with { Account = issuer.DetractionAccount } : null, r.Perception, r.Prepaid);
        using var ms = new MemoryStream();
        UblInvoiceBuilder.Build(data).Save(ms);
        var id = Guid.NewGuid();
        // Las boletas (y sus notas, serie B) no se envían una a una: se informan en el resumen diario.
        var delivery = r.Series.StartsWith('B') ? "summary" : "direct";
        var summary = delivery == "summary"
            ? System.Text.Json.JsonSerializer.Serialize(new SummaryData(r.Customer.DocType, r.Customer.DocNumber, r.Currency, r.Taxable, r.Exempt, r.Unaffected, r.Igv, r.Total, r.Reference?.DocTypeCode, r.Reference?.Number, r.IgvRate, r.Perception), Json) : null;
        await using var cmd = new NpgsqlCommand("insert into einvoicing.documents(id, source_id, doc_type_code, series, number, xml_unsigned, status, delivery, issue_date, summary_data) values (@id, @src, @t, @s, @n, @x, 'pending', @dl, @d, @sd::jsonb)", c, tx);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("src", sourceId); cmd.Parameters.AddWithValue("t", r.DocTypeCode);
        cmd.Parameters.AddWithValue("s", r.Series); cmd.Parameters.AddWithValue("n", r.Number); cmd.Parameters.AddWithValue("x", ms.ToArray());
        cmd.Parameters.AddWithValue("dl", delivery); cmd.Parameters.AddWithValue("d", r.IssueDate); cmd.Parameters.AddWithValue("sd", (object?)summary ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
        return new(id, null);
    }

    public async Task<PrepareResult> PrepareWithholdingAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, WithholdingRequest r, CancellationToken ct = default)
    {
        var issuer = await IssuerAsync(c, tx, ct);
        if (issuer is null) return new(null, "Faltan los datos del emisor (RUC y razón social) de facturación electrónica.");
        using var ms = new MemoryStream();
        WithholdingXmlBuilder.Build(r, PartyOf(issuer)).Save(ms);
        var id = Guid.NewGuid();
        await using var cmd = new NpgsqlCommand("insert into einvoicing.documents(id, source_id, doc_type_code, series, number, xml_unsigned, status, delivery, issue_date) values (@id, @src, @t, @s, @n, @x, 'pending', 'direct', @d)", c, tx);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("src", sourceId); cmd.Parameters.AddWithValue("t", r.DocTypeCode);
        cmd.Parameters.AddWithValue("s", r.Series); cmd.Parameters.AddWithValue("n", r.Number); cmd.Parameters.AddWithValue("x", ms.ToArray()); cmd.Parameters.AddWithValue("d", r.IssueDate);
        await cmd.ExecuteNonQueryAsync(ct);
        return new(id, null);
    }

    public async Task<string?> DiscardUnsentAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, string reason, CancellationToken ct = default)
    {
        await using var upd = new NpgsqlCommand("""
            update einvoicing.documents set status = 'rejected', response_code = 'EXCL', response_description = @rd, last_error = null
            where source_id = @s and status = 'pending' and attempts = 0 and sending_since is null
            """, c, tx);
        upd.Parameters.AddWithValue("s", sourceId); upd.Parameters.AddWithValue("rd", "No se envió: " + reason);
        return await upd.ExecuteNonQueryAsync(ct) == 1 ? null : "El comprobante electrónico ya se intentó enviar: reintente el envío para conocer su estado.";
    }

    internal const string InfoCols = "id, source_id, doc_type_code, series, number, status, response_code, response_description, environment, attempts, last_attempt_at, last_error, created_at, delivery, voided_at, " +
        "exists(select 1 from einvoicing.batch_items i join einvoicing.batches b on b.id = i.batch_id where i.document_id = documents.id and i.condition = 3 and b.status in ('pending', 'sent', 'send_error'))";
    internal static ElectronicDocInfo ReadInfo(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), $"{r.GetString(3)}-{r.GetInt64(4):00000000}", r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8), r.GetInt32(9),
        r.IsDBNull(10) ? null : r.GetFieldValue<DateTimeOffset>(10), r.IsDBNull(11) ? null : r.GetString(11), r.GetFieldValue<DateTimeOffset>(12), r.GetString(13),
        r.IsDBNull(14) ? null : r.GetFieldValue<DateTimeOffset>(14), r.GetBoolean(15));

    public async Task<(string Ruc, string LegalName)?> IssuerIdentityAsync(NpgsqlConnection c, CancellationToken ct = default) =>
        await IssuerAsync(c, null, ct) is { } i ? (i.Ruc, i.LegalName) : null;

    public async Task<IReadOnlyDictionary<Guid, string>> StatusesAsync(NpgsqlConnection c, IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("select source_id, status from einvoicing.documents where source_id = any(@ids)", c);
        cmd.Parameters.AddWithValue("ids", ids.ToArray());
        var map = new Dictionary<Guid, string>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) map[r.GetGuid(0)] = r.GetString(1);
        return map;
    }

    public async Task<ElectronicDocInfo?> GetAsync(NpgsqlConnection c, Guid invoiceId, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand($"select {InfoCols} from einvoicing.documents where source_id = @i", c);
        cmd.Parameters.AddWithValue("i", invoiceId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadInfo(r) : null;
    }

    private static async Task Release(NpgsqlConnection c, Guid docId, string? error, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("update einvoicing.documents set sending_since = null, last_error = @e where id = @id", c);
        cmd.Parameters.AddWithValue("id", docId); cmd.Parameters.AddWithValue("e", (object?)error ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<ElectronicDocInfo?> SendAsync(NpgsqlConnection c, Guid invoiceId, CancellationToken ct = default)
    {
        // 1) reservar el envío (evita que dos envíos simultáneos choquen y que el segundo vea un «duplicado»)
        Guid docId; string type, series; long number; byte[] unsigned; byte[]? signed;
        await using (var claim = new NpgsqlCommand("""
            update einvoicing.documents set sending_since = now()
            where source_id = @i and delivery = 'direct' and status in ('pending', 'send_error') and (sending_since is null or sending_since < now() - @t)
            returning id, doc_type_code, series, number, xml_unsigned, xml_signed
            """, c))
        {
            claim.Parameters.AddWithValue("i", invoiceId); claim.Parameters.AddWithValue("t", ClaimTimeout);
            await using var r = await claim.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) { await r.CloseAsync(); return await GetAsync(c, invoiceId, ct); }   // ya resuelto o en curso
            docId = r.GetGuid(0); type = r.GetString(1); series = r.GetString(2); number = r.GetInt64(3); unsigned = r.GetFieldValue<byte[]>(4); signed = r.IsDBNull(5) ? null : r.GetFieldValue<byte[]>(5);
        }

        try
        {
            var gateway = sp.GetService<IOseGateway>();
            if (gateway is null) { await Release(c, docId, "No hay un OSE configurado (Ose:Mode).", ct); return await GetAsync(c, invoiceId, ct); }

            // 2) firmar una sola vez y guardar el XML firmado antes de enviarlo (los reintentos envían exactamente el mismo)
            var issuer = await IssuerAsync(c, null, ct);
            if (signed is null)
            {
                var cert = issuer is null ? null : certificates.Get(issuer.Ruc);
                if (cert is null) { await Release(c, docId, "No hay certificado digital configurado para firmar.", ct); return await GetAsync(c, invoiceId, ct); }
                signed = XmlSigner.Sign(XDocument.Load(new MemoryStream(unsigned)), cert);
                await using var save = new NpgsqlCommand("update einvoicing.documents set xml_signed = @x where id = @id and xml_signed is null", c);
                save.Parameters.AddWithValue("x", signed); save.Parameters.AddWithValue("id", docId);
                await save.ExecuteNonQueryAsync(ct);
            }

            // 3) enviar
            var baseName = FileNames.Base(issuer!.Ruc, type, series, number);
            OseResponse resp;
            try { resp = await gateway.SendBillAsync(FileNames.Zip(baseName), Packaging.Zip(FileNames.Xml(baseName), signed), ct); }
            catch (Exception e) when (IsTransport(e)) { resp = new(false, null, null, "Error de comunicación con el OSE: " + e.GetType().Name); }

            var cdr = resp.Delivered && resp.ReceiptZip is not null ? CdrReader.Parse(resp.ReceiptZip) : null;
            string status, error = ""; string? code = null, desc = null, env = null;
            if (cdr is not null) { status = cdr.Accepted ? EDocStatuses.Accepted : EDocStatuses.Rejected; code = cdr.ResponseCode; desc = cdr.Description; env = cdr.Environment; }
            else { status = EDocStatuses.SendError; error = resp.Delivered ? "El OSE respondió con una constancia ilegible." : resp.TransportError ?? "El OSE no respondió."; }

            await using var tx = await c.BeginTransactionAsync(ct);
            await using var upd = new NpgsqlCommand("""
                update einvoicing.documents set status = @st, cdr = @cdr, response_code = @rc, response_description = @rd, environment = @env, last_error = @err,
                    attempts = attempts + 1, last_attempt_at = now(), sending_since = null, accepted_at = case when @st = 'accepted' then now() else accepted_at end
                where id = @id
                """, c, tx);
            upd.Parameters.AddWithValue("st", status); upd.Parameters.AddWithValue("cdr", (object?)(cdr is not null ? resp.ReceiptZip : null) ?? DBNull.Value);
            upd.Parameters.AddWithValue("rc", (object?)code ?? DBNull.Value); upd.Parameters.AddWithValue("rd", (object?)desc ?? DBNull.Value);
            upd.Parameters.AddWithValue("env", (object?)env ?? DBNull.Value); upd.Parameters.AddWithValue("err", error == "" ? DBNull.Value : error); upd.Parameters.AddWithValue("id", docId);
            await upd.ExecuteNonQueryAsync(ct);
            if (status == EDocStatuses.Rejected)
                foreach (var listener in sp.GetServices<IVoidingListener>()) await listener.OnRejectedAsync(c, tx, invoiceId, ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await Release(c, docId, "Error interno al enviar; se reintentará.", CancellationToken.None);
            throw;
        }
        return await GetAsync(c, invoiceId, ct);
    }
}
