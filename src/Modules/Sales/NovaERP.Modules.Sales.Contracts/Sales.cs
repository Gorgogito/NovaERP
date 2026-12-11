using NovaERP.BuildingBlocks;
namespace NovaERP.Modules.Sales.Contracts;

public static class SalesPermissions
{
    public const string Read = "sales.read";
    public const string Manage = "sales.manage";        // crear, editar, cancelar, convertir
    public const string Confirm = "sales.confirm";      // confirmar pedidos
    public const string Invoice = "sales.invoice";      // emitir comprobantes
    public const string Void = "sales.void";          // anular comprobantes
    public const string Setup = "sales.setup";          // cuentas contables e IGV
    public static readonly IReadOnlyList<string> All = [Read, Manage, Confirm, Invoice, Void, Setup];
}

/// <summary>Códigos SUNAT verificados (docs/09): catálogo 01 (tipo de documento), 07 (afectación del IGV) y 05 (tributo).</summary>
public static class Sunat
{
    public const string InvoiceCode = "01", BoletaCode = "03", CreditNoteCode = "07", DebitNoteCode = "08";

    /// <summary>Afectación interna → código del catálogo 07 (operación onerosa).</summary>
    public static string AffectationCode(string affectation) => affectation switch { "taxed" => "10", "exempt" => "20", "unaffected" => "30", _ => throw new ArgumentOutOfRangeException(nameof(affectation)) };

    /// <summary>Afectación interna → tipo de tributo del catálogo 05 (código, nombre UN/ECE 5153).</summary>
    public static (string Code, string Name, string UnEce) TaxType(string affectation) => affectation switch
    {
        "taxed" => ("1000", "IGV", "VAT"), "exempt" => ("9997", "EXO", "VAT"), "unaffected" => ("9998", "INA", "FRE"), _ => throw new ArgumentOutOfRangeException(nameof(affectation)),
    };
}

public static class SalesDocTypes { public const string Quotation = "quotation", Order = "order"; }

public static class OrderStatuses
{
    public const string Draft = "draft", PendingApproval = "pending_approval", Confirmed = "confirmed", Invoiced = "invoiced", Converted = "converted", Cancelled = "cancelled";
}

/// <summary>Claves de parámetros de ventas (con vigencia) y sus valores iniciales sugeridos.</summary>
public static class SalesParameters
{
    public const string IgvRate = "tax.igv_rate";
    public const string Receivable = "sales.account.receivable", RevenueGoods = "sales.account.revenue_goods", RevenueServices = "sales.account.revenue_services",
        Igv = "sales.account.igv", Cogs = "sales.account.cogs", Inventory = "sales.account.inventory";
    /// <summary>Cuentas de las notas de crédito según su motivo (opcionales; sin ellas se usan 709 y 741 si existen en el plan, y si no, las cuentas de ingresos).</summary>
    public const string Returns = "sales.account.returns", ReturnsServices = "sales.account.returns_services", DiscountsGranted = "sales.account.discounts_granted";
    /// <summary>Importe total de la boleta que, si lo supera, exige identificar al adquirente (SUNAT: «supere los S/ 700»).</summary>
    public const string BoletaIdThreshold = "sales.boleta.id_threshold";
    /// <summary>Ingresos de las notas de débito por intereses y por penalidades.</summary>
    public const string InterestIncome = "sales.account.interest_income", PenaltyIncome = "sales.account.penalty_income";

    public static readonly IReadOnlyDictionary<string, (string Value, string Source)> Defaults = new Dictionary<string, (string, string)>
    {
        [IgvRate] = ("0.18", "Tasa total 18% (IGV + IPM; en 2026: 15,5% + 2,5%, Ley 32387) — verificar vigencia"),
        [Receivable] = ("121", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [RevenueGoods] = ("701", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [RevenueServices] = ("703", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [Igv] = ("40111", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [Cogs] = ("691", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [Inventory] = ("201", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [InterestIncome] = ("77", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [PenaltyIncome] = ("75", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [BoletaIdThreshold] = ("700", "SUNAT: la boleta que supera S/ 700 identifica al adquirente (orientacion.sunat.gob.pe/03-boleta-de-venta)"),
    };
}

public sealed record OrderLineInput(Guid ItemId, Guid? WarehouseId, decimal Quantity, decimal? UnitPrice, decimal DiscountPct);
public sealed record SaveOrderRequest(string? DocType, Guid PartnerId, DateOnly IssueDate, DateOnly? ValidUntil, string? Notes, IReadOnlyList<OrderLineInput> Lines, string? CurrencyCode = null);

public sealed record OrderLineDto(int LineNo, Guid ItemId, string ItemCode, string Description, string UomCode, Guid? WarehouseId, string Kind,
    decimal Quantity, decimal UnitPrice, decimal DiscountPct, string Affectation, decimal NetAmount);
public sealed record OrderDto(Guid Id, string Number, string DocType, string Status, Guid PartnerId, string PartnerName, string PartnerDocType, string? PartnerDocNumber,
    DateOnly IssueDate, DateOnly? ValidUntil, string? Notes, Guid? QuotationId, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal IgvRate, decimal Total,
    Guid? ApprovalRequestId, Guid? InvoiceId, IReadOnlyList<OrderLineDto> Lines, IReadOnlyList<AdvanceSummary>? Advances = null, string CurrencyCode = "PEN");
/// <summary>Anticipo facturado sobre un pedido. Base sin IGV; Total con IGV. Applied = descontado en la factura final; Reverted = anulado o devuelto.</summary>
public sealed record AdvanceSummary(Guid Id, string DocTypeCode, string Number, DateOnly IssueDate, string Affectation, decimal Base, decimal Total, bool Applied, bool Reverted);
/// <summary>Amount incluye el IGV cuando la afectación es gravada.</summary>
public sealed record AdvanceRequest(string SeriesCode, DateOnly? IssueDate, DateOnly? DueDate, decimal Amount, string? Affectation = null, string? Description = null);
/// <summary>Ventas netas del mes en soles, con IGV: comprobantes más notas de débito menos notas de crédito, sin anulados ni revertidos.</summary>
public sealed record SalesMonth(string Month, decimal Total, int Documents);

public sealed record OrderSummary(Guid Id, string Number, string DocType, string Status, string PartnerName, DateOnly IssueDate, decimal Total, string CurrencyCode = "PEN");

public sealed record InvoiceRequest(string SeriesCode, DateOnly? IssueDate, DateOnly? DueDate, string? DetractionCode = null,
    HydrobiologicalData? Fishing = null, CargoTransportData? Cargo = null, string? PerceptionRegime = null);
public sealed record InvoiceLineDto(int LineNo, string ItemCode, string Description, decimal Quantity, decimal UnitPrice, decimal DiscountPct, string Affectation, decimal NetAmount, decimal CostValue);
public sealed record ElectronicStatusDto(Guid DocumentId, string Status, string? ResponseCode, string? ResponseDescription, string? Environment, int Attempts, string? LastError, DateTimeOffset? VoidedAt = null, bool VoidPending = false);
public sealed record VoidRequest(string Reason);
/// <summary>Reemisión de un rechazado. Todo es opcional: misma serie y, dentro del plazo de envío, misma fecha.</summary>
public sealed record ReissueRequest(string? SeriesCode = null, DateOnly? IssueDate = null, DateOnly? DueDate = null);
public sealed record InvoiceDto(Guid Id, string DocTypeCode, string Number, Guid OrderId, string OrderNumber, string PartnerName, string PartnerDocType, string? PartnerDocNumber, DateOnly IssueDate, DateOnly DueDate,
    decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, decimal CostOfSales, string? JournalNumber, string? InventoryNumber, IReadOnlyList<InvoiceLineDto> Lines, ElectronicStatusDto? Electronic = null, IReadOnlyList<NoteSummary>? Notes = null,
    bool Reverted = false,                                                               // anulado, revertido o reemplazado
    DateOnly? OperationDate = null, string? ReplacesNumber = null, string? ReplacedByNumber = null,
    string? DetractionCode = null, decimal DetractionAmount = 0, decimal PerceptionAmount = 0,
    bool IsAdvance = false, decimal AdvanceTotal = 0, string CurrencyCode = "PEN", decimal ExchangeRate = 1);
public sealed record InvoiceSummary(Guid Id, string DocTypeCode, string Number, string PartnerName, DateOnly IssueDate, decimal Total, string CurrencyCode = "PEN");

/// <summary>Motivos admitidos de notas de crédito (catálogo 09) y débito (catálogo 10). Los demás motivos aún no se soportan.</summary>
public static class NoteReasons
{
    public const string Annulment = "01", WrongRuc = "02", ItemDiscount = "05", TotalReturn = "06", ItemReturn = "07", ValueDecrease = "09";
    public const string Interest = "01", ValueIncrease = "02", Penalty = "03";
    public static readonly IReadOnlyDictionary<string, string> Credit = new Dictionary<string, string>
    {
        [Annulment] = "Anulación de la operación", [WrongRuc] = "Anulación por error en el RUC", [ItemDiscount] = "Descuento por ítem",
        [TotalReturn] = "Devolución total", [ItemReturn] = "Devolución por ítem", [ValueDecrease] = "Disminución en el valor",
    };
    public static readonly IReadOnlyDictionary<string, string> Debit = new Dictionary<string, string>
    {
        [Interest] = "Intereses por mora", [ValueIncrease] = "Aumento en el valor", [Penalty] = "Penalidades u otros conceptos",
    };
    public static bool IsTotal(string code) => code is Annulment or WrongRuc or TotalReturn;
    public static bool ReturnsStock(string code) => code is Annulment or WrongRuc or TotalReturn or ItemReturn;
}

/// <param name="InvoiceLineNo">Notas de crédito parciales: línea del comprobante que se ajusta.</param>
/// <param name="Quantity">Devolución por ítem: cantidad devuelta.</param>
/// <param name="Amount">Rebajas y notas de débito: importe sin IGV.</param>
public sealed record NoteLineInput(int? InvoiceLineNo, decimal? Quantity, decimal? Amount, string? Description, string? Affectation);
public sealed record NoteRequest(string SeriesCode, string ReasonCode, string Reason, DateOnly? IssueDate, IReadOnlyList<NoteLineInput>? Lines);
public sealed record NoteLineDto(int LineNo, int? InvoiceLineNo, string ItemCode, string Description, decimal Quantity, decimal UnitValue, string Affectation, decimal NetAmount);
public sealed record NoteDto(Guid Id, string DocTypeCode, string Number, Guid InvoiceId, string InvoiceNumber, string PartnerName, string ReasonCode, string Reason, DateOnly IssueDate,
    decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, string JournalNumber, string? InventoryNumber, IReadOnlyList<NoteLineDto> Lines, ElectronicStatusDto? Electronic = null, IReadOnlyList<string>? Warnings = null);
public sealed record NoteSummary(Guid Id, string DocTypeCode, string Number, string ReasonCode, DateOnly IssueDate, decimal Total, bool IsVoided, string? ElectronicStatus = null, string? ReplacedByNumber = null);

public sealed record SetupItem(string Key, string? CurrentValue, string SuggestedValue, string SuggestedSource);
public sealed record SetupStatus(bool Complete, IReadOnlyList<SetupItem> Items);

/// <summary>Comprobantes de venta de un mes (por fecha de emisión), para el registro de ventas.</summary>
public interface ISalesRegister
{
    Task<IReadOnlyList<NovaERP.BuildingBlocks.RegisterDocument>> DocumentsAsync(Npgsql.NpgsqlConnection c, int year, int month, CancellationToken ct = default);
}
