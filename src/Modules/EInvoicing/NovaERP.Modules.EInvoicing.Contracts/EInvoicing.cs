namespace NovaERP.Modules.EInvoicing.Contracts;

public static class EInvoicePermissions
{
    public const string Read = "einvoicing.read";
    public const string Send = "einvoicing.send";
    public static readonly IReadOnlyList<string> All = [Read, Send];
}

/// <summary>Parte de un comprobante (emisor o adquirente). DocType según catálogo 06 de SUNAT ("6" = RUC).</summary>
public sealed record EInvoiceParty(string DocType, string DocNumber, string Name, string? TradeName = null, string? Address = null);

/// <summary>Línea del comprobante. UnitValue = valor unitario sin IGV; Affectation: taxed | exempt | unaffected.</summary>
public sealed record EInvoiceLine(int LineNo, string ItemCode, string Description, string UnitCode, decimal Quantity, decimal UnitValue,
    decimal DiscountPct, string Affectation, decimal NetAmount);

/// <summary>Datos de un comprobante listos para generar el XML UBL 2.1 (factura 01 o boleta 03).</summary>
public sealed record EInvoiceData(string DocTypeCode, string Series, long Number, DateOnly IssueDate, TimeOnly IssueTime, DateOnly? DueDate,
    string Currency, string OperationType, EInvoiceParty Issuer, EInvoiceParty Customer, decimal IgvRate,
    decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, bool OnCredit, IReadOnlyList<EInvoiceLine> Lines)
{
    public string DisplayNumber => $"{Series}-{Number:00000000}";
}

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
}
