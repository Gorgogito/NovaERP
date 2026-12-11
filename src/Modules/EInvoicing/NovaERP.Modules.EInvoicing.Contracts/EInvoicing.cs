using NovaERP.BuildingBlocks;
using Npgsql;

namespace NovaERP.Modules.EInvoicing.Contracts;

public static class EInvoicePermissions
{
    public const string Read = "einvoicing.read";
    public const string Send = "einvoicing.send";
    public const string Setup = "einvoicing.setup";     // datos del emisor
    public static readonly IReadOnlyList<string> All = [Read, Send, Setup];
}

/// <summary>Parte de un comprobante (emisor o adquirente). DocType según catálogo 06 de SUNAT ("6" = RUC).</summary>
public sealed record EInvoiceParty(string DocType, string DocNumber, string Name, string? TradeName = null, string? Address = null);

/// <summary>Línea del comprobante. UnitValue = valor unitario sin IGV; Affectation: taxed | exempt | unaffected.</summary>
public sealed record EInvoiceLine(int LineNo, string ItemCode, string Description, string UnitCode, decimal Quantity, decimal UnitValue,
    decimal DiscountPct, string Affectation, decimal NetAmount);

/// <summary>Datos de un comprobante listos para generar el XML UBL 2.1 (factura 01 o boleta 03).</summary>
public sealed record EInvoiceData(string DocTypeCode, string Series, long Number, DateOnly IssueDate, TimeOnly IssueTime, DateOnly? DueDate,
    string Currency, string OperationType, EInvoiceParty Issuer, EInvoiceParty Customer, decimal IgvRate,
    decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, bool OnCredit, IReadOnlyList<EInvoiceLine> Lines, NoteReference? Reference = null, DetractionData? Detraction = null, PerceptionData? Perception = null, IReadOnlyList<PrepaidData>? Prepaid = null)
{
    public string DisplayNumber => $"{Series}-{Number:00000000}";
}

/// <summary>Comprobante que una nota modifica, con el motivo (catálogos 09 y 10) y su sustento.</summary>
public sealed record NoteReference(string DocTypeCode, string Number, string ReasonCode, string Reason);

/// <summary>Detracción de la operación (catálogo 54). La cuenta del Banco de la Nación la aporta el módulo desde los datos del emisor.</summary>
public sealed record DetractionData(string Code, decimal Percent, decimal Amount, string? Account = null,
    HydrobiologicalData? Fishing = null, CargoTransportData? Cargo = null);

/// <summary>Resultado del envío al OSE. Delivered=false: no hubo respuesta del servicio (reintentable).</summary>
public sealed record OseResponse(bool Delivered, string? ReceiptFileName, byte[]? ReceiptZip, string? TransportError);

/// <summary>Constancia de recepción (CDR) ya interpretada.</summary>
public sealed record ReceiptInfo(bool Accepted, string ResponseCode, string Description, string ReferenceId, string? Environment);

/// <summary>Puerto hacia el OSE (ADR 0006): implementado por el emulador y, más adelante, por el adaptador del OSE real.</summary>
public interface IOseGateway
{
    /// <summary>"SIMULACION" para el emulador; nunca se confunde con un ambiente real.</summary>
    string Environment { get; }
    /// <summary>Envía un ZIP con un único XML firmado y devuelve el ZIP del CDR.</summary>
    Task<OseResponse> SendBillAsync(string zipFileName, byte[] zip, CancellationToken ct = default);
    /// <summary>Envía un resumen diario o una comunicación de baja; se procesa en diferido y se consulta con el ticket.</summary>
    Task<OseTicket> SendSummaryAsync(string zipFileName, byte[] zip, CancellationToken ct = default);
    Task<OseStatus> GetStatusAsync(string ticket, CancellationToken ct = default);
}

public sealed record OseTicket(bool Delivered, string? Ticket, string? TransportError);
/// <summary>StatusCode: "0" procesado, "98" en proceso, "99" procesado con errores (manual del programador, docs/09).</summary>
public sealed record OseStatus(bool Delivered, string? StatusCode, byte[]? ReceiptZip, string? TransportError);

public static class BatchKinds { public const string Summary = "summary", Voided = "voided", Reversal = "reversal"; }
public static class BatchStatuses { public const string Pending = "pending", Sent = "sent", Accepted = "accepted", Rejected = "rejected", SendError = "send_error"; }

/// <summary>Envío agrupado: resumen diario de boletas (RC) o comunicación de baja (RA).</summary>
public sealed record BatchInfo(Guid Id, string Kind, string Code, DateOnly ReferenceDate, string Status, string? Ticket, string? ResponseCode, string? ResponseDescription,
    string? Environment, int Attempts, string? LastError, int Documents, DateTimeOffset CreatedAt);
public sealed record CreateSummaryRequest(DateOnly Date);
public sealed record ExcludeDocumentRequest(string? Reason);

public static class EDocStatuses { public const string Pending = "pending", Accepted = "accepted", Rejected = "rejected", SendError = "send_error"; }

/// <summary>Comprobante a generar (sin el emisor: lo aporta el módulo desde sus datos de configuración).</summary>
public sealed record EInvoiceRequest(string DocTypeCode, string Series, long Number, DateOnly IssueDate, TimeOnly IssueTime, DateOnly? DueDate, string Currency, string OperationType,
    EInvoiceParty Customer, decimal IgvRate, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, bool OnCredit, IReadOnlyList<EInvoiceLine> Lines,
    NoteReference? Reference = null, DetractionData? Detraction = null, PerceptionData? Perception = null, IReadOnlyList<PrepaidData>? Prepaid = null);

/// <summary>Anticipo que descuenta la factura final. DocTypeCode es el del catálogo 12 (02 factura, 03 boleta); Base sin IGV y Total con IGV.</summary>
public sealed record PrepaidData(string DocTypeCode, string Number, string Affectation, decimal Base, decimal Total, DateOnly PaidDate);

/// <summary>Percepción cobrada en la propia venta al contado (catálogo 53 para el código del cargo; Regime es el del catálogo 22).</summary>
public sealed record PerceptionData(string Regime, string ChargeCode, decimal Rate, decimal Base, decimal Amount);

public static class WithholdingDocTypes { public const string Retention = "20", Perception = "40"; }

/// <summary>Comprobante cancelado que sustenta una retención o percepción. Paid = importe cancelado sin la retención ni la percepción.</summary>
public sealed record WithholdingLine(string DocTypeCode, string Number, DateOnly IssueDate, decimal Total, int PaymentNumber, decimal Paid, decimal Amount);

/// <summary>Comprobante de retención (20) o de percepción (40). Receiver = proveedor retenido o cliente percibido.</summary>
public sealed record WithholdingRequest(string DocTypeCode, string Series, long Number, DateOnly IssueDate, TimeOnly IssueTime,
    EInvoiceParty Receiver, string RegimeCode, decimal Rate, IReadOnlyList<WithholdingLine> Lines);

/// <param name="SourceId">Documento de ventas que lo originó (factura, boleta o nota).</param>
/// <param name="Delivery">"direct" (envío individual) o "summary" (se informa en el resumen diario).</param>
public sealed record ElectronicDocInfo(Guid Id, Guid SourceId, string DocTypeCode, string Number, string Status, string? ResponseCode, string? ResponseDescription,
    string? Environment, int Attempts, DateTimeOffset? LastAttemptAt, string? LastError, DateTimeOffset CreatedAt, string Delivery, DateTimeOffset? VoidedAt = null, bool VoidPending = false);

public sealed record VoidResult(Guid? BatchId, string? Error) { public bool Ok => BatchId is not null; }

/// <summary>Lo implementa el módulo dueño del documento: reacciona cuando su baja es aceptada. Devuelve el motivo si no puede registrarla.</summary>
public interface IVoidingListener
{
    Task<string?> OnVoidedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, string reason, Guid? userId, CancellationToken ct = default);
    /// <summary>La baja fue rechazada: el documento sigue vigente.</summary>
    Task OnVoidRejectedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default);
    /// <summary>SUNAT/OSE rechazó el comprobante: no tiene validez mientras no se regularice.</summary>
    Task OnRejectedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default);
}

public sealed record PrepareResult(Guid? DocumentId, string? Error) { public bool Ok => DocumentId is not null; }

/// <param name="DetractionAccount">Cuenta del Banco de la Nación donde los clientes depositan las detracciones.</param>
public sealed record IssuerDto(string Ruc, string LegalName, string? TradeName, string? Address, string? DetractionAccount = null);

/// <summary>Puerto de facturación electrónica para otros módulos (ventas).</summary>
public interface IElectronicInvoicing
{
    Task<bool> IssuerConfiguredAsync(NpgsqlConnection c, CancellationToken ct = default);
    Task<(string Ruc, string LegalName)?> IssuerIdentityAsync(NpgsqlConnection c, CancellationToken ct = default);
    /// <summary>Estado electrónico de cada comprobante que tenga uno.</summary>
    Task<IReadOnlyDictionary<Guid, string>> StatusesAsync(NpgsqlConnection c, IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
    /// <summary>Genera y guarda el XML UBL del comprobante dentro de la transacción del documento (queda en estado pendiente de envío).</summary>
    Task<PrepareResult> PrepareAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid invoiceId, EInvoiceRequest request, CancellationToken ct = default);
    /// <summary>Igual que <see cref="PrepareAsync"/>, para un comprobante de retención o percepción.</summary>
    Task<PrepareResult> PrepareWithholdingAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, WithholdingRequest request, CancellationToken ct = default);
    /// <summary>Deja sin efecto un comprobante que nunca se envió. Devuelve el motivo si ya no es posible.</summary>
    Task<string?> DiscardUnsentAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, string reason, CancellationToken ct = default);
    /// <summary>Firma (si falta) y envía al OSE. Nunca lanza por fallas del OSE: el resultado queda en el estado del documento.</summary>
    Task<ElectronicDocInfo?> SendAsync(NpgsqlConnection c, Guid invoiceId, CancellationToken ct = default);
    Task<ElectronicDocInfo?> GetAsync(NpgsqlConnection c, Guid invoiceId, CancellationToken ct = default);
    /// <summary>Genera, dentro de la transacción del llamador, la baja de un comprobante aceptado. Se envía con <see cref="ProcessBatchAsync"/>.</summary>
    Task<VoidResult> RequestVoidAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, string reason, Guid? userId, CancellationToken ct = default);
    Task<BatchInfo?> ProcessBatchAsync(NpgsqlConnection c, Guid batchId, CancellationToken ct = default);
}
