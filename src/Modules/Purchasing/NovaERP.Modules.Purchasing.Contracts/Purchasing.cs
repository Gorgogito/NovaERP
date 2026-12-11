namespace NovaERP.Modules.Purchasing.Contracts;

public static class PurchasingPermissions
{
    public const string Read = "purchasing.read";
    public const string Manage = "purchasing.manage";     // órdenes de compra
    public const string Confirm = "purchasing.confirm";
    public const string Receive = "purchasing.receive";   // recepciones en almacén
    public const string Bill = "purchasing.bill";         // facturas de proveedor
    public const string Reverse = "purchasing.reverse";
    public const string Setup = "purchasing.setup";
    public static readonly IReadOnlyList<string> All = [Read, Manage, Confirm, Receive, Bill, Reverse, Setup];
}

public static class PurchaseStatuses
{
    public const string Draft = "draft", PendingApproval = "pending_approval", Confirmed = "confirmed", Closed = "closed", Cancelled = "cancelled";
}

/// <summary>Comprobantes de proveedor admitidos (con derecho a crédito fiscal del IGV).</summary>
public static class SupplierDocTypes
{
    public const string Invoice = "01", Utility = "14";
    public static readonly IReadOnlyList<string> All = [Invoice, Utility];
}

public static class PurchasingParameters
{
    public const string IgvRate = "tax.igv_rate";
    public const string Purchases = "purchase.account.purchases";
    public const string StockVariation = "purchase.account.stock_variation";
    public const string Inventory = "purchase.account.inventory";
    public const string Igv = "purchase.account.igv";
    public const string NotInvoiced = "purchase.account.received_not_invoiced";
    public const string Payable = "purchase.account.payable";
    public const string Services = "purchase.account.services";
    public const string CostOfSales = "purchase.account.cost_of_sales";
    public const string FeesPayable = "purchase.account.fees_payable";
    public const string FeesWithholding = "purchase.account.fees_withholding";
    /// <summary>Retención de cuarta categoría: tasa y monto del recibo desde el que se aplica.</summary>
    public const string FeesWithholdingRate = "tax.fees_withholding_rate", FeesWithholdingFrom = "tax.fees_withholding_from";

    public static readonly IReadOnlyDictionary<string, (string Value, string Source)> Defaults = new Dictionary<string, (string, string)>
    {
        [IgvRate] = ("0.18", "Tasa total 18% (IGV + IPM; en 2026: 15,5% + 2,5%, Ley 32387) — verificar vigencia"),
        [Purchases] = ("601", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [StockVariation] = ("611", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [Inventory] = ("201", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [Igv] = ("40111", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [NotInvoiced] = ("4211", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [Payable] = ("4212", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [Services] = ("639", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [CostOfSales] = ("691", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [FeesPayable] = ("424", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [FeesWithholding] = ("40172", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [FeesWithholdingRate] = ("0.08", "Retención de 4ta categoría (orientacion.sunat.gob.pe, consultado 2026-12) — verificar vigencia"),
        [FeesWithholdingFrom] = ("1500", "Recibos mayores a S/ 1,500 (orientacion.sunat.gob.pe, consultado 2026-12) — verificar vigencia"),
    };
}

public sealed record PurchaseLineInput(Guid ItemId, Guid? WarehouseId, decimal Quantity, decimal UnitPrice, decimal DiscountPct);
public sealed record SavePurchaseOrderRequest(Guid PartnerId, DateOnly IssueDate, DateOnly? ExpectedDate, string? Notes, IReadOnlyList<PurchaseLineInput> Lines, string? CurrencyCode = null);
public sealed record PurchaseOrderLineDto(int LineNo, Guid ItemId, string ItemCode, string Description, string UomCode, Guid? WarehouseId, string Kind,
    decimal Quantity, decimal UnitPrice, decimal DiscountPct, string Affectation, decimal NetAmount, decimal ReceivedQuantity, decimal BilledQuantity);
public sealed record ReceiptSummary(Guid Id, string Number, DateOnly Date, string? Reference, decimal Amount, bool IsReversed, string? JournalNumber, string? InventoryNumber);
public sealed record PurchaseInvoiceSummary(Guid Id, string DocTypeCode, string Number, Guid PartnerId, string PartnerName, DateOnly IssueDate, DateOnly DueDate, decimal Total, bool IsReversed, bool IsAdvance = false, bool Applied = false, string CurrencyCode = "PEN");
public sealed record PurchaseOrderDto(Guid Id, string Number, string Status, Guid PartnerId, string PartnerName, string PartnerDocType, string? PartnerDocNumber,
    DateOnly IssueDate, DateOnly? ExpectedDate, string? Notes, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, Guid? ApprovalRequestId,
    IReadOnlyList<PurchaseOrderLineDto> Lines, IReadOnlyList<ReceiptSummary> Receipts, IReadOnlyList<PurchaseInvoiceSummary> Invoices, string CurrencyCode = "PEN", IReadOnlyList<ImportSummary>? Imports = null);
public sealed record PurchaseOrderSummary(Guid Id, string Number, string Status, string PartnerName, DateOnly IssueDate, decimal Total, string CurrencyCode = "PEN");

/// <summary>Declaración de importación. Flete y seguro en la moneda del proveedor (se le pagan a él); aranceles, IGV y percepción en soles (se pagan a CustomsPartnerId).</summary>
/// <param name="Lines">null = toda la mercadería pendiente.</param>
public sealed record ImportRequest(string CustomsCode, string DamNumber, DateOnly? Date, Guid CustomsPartnerId, string InvoiceNumber, DateOnly InvoiceDate,
    decimal FreightInsurance, decimal Duties, decimal Igv, decimal Perception, IReadOnlyList<QuantityInput>? Lines,
    decimal Insurance = 0, DateOnly? IgvPaidDate = null, string? CustomsPaidTo = null);
// Insurance: parte de FreightInsurance que es seguro (el resto es flete). IgvPaidDate: fecha de pago del IGV en aduana (crédito fiscal y registro de compras).
// CustomsPaidTo: «agent» (agente de aduana que adelanta y factura, por defecto) o «sunat» (se pagan directo a SUNAT).
public sealed record ImportSummary(Guid Id, string Number, DateOnly Date, decimal LandedCost, decimal TaxesPayable, bool IsReversed, string? Warning = null);

public sealed record QuantityInput(int LineNo, decimal Quantity);
/// <param name="Lines">null = todo lo pendiente.</param>
public sealed record ReceiptRequest(DateOnly? Date, string? Reference, IReadOnlyList<QuantityInput>? Lines);
/// <param name="Igv">IGV que muestra el comprobante; si difiere del calculado en más de 1.00 se rechaza.</param>
/// <param name="Lines">null = todo lo recibido (y los servicios) sin facturar.</param>
public sealed record PurchaseInvoiceRequest(string DocTypeCode, string Series, string Number, DateOnly IssueDate, DateOnly? DueDate, DateOnly? PostingDate, decimal? Igv, IReadOnlyList<QuantityInput>? Lines, string? DetractionCode = null, decimal? ReferenceValue = null, IReadOnlyList<Guid>? AdvanceIds = null);
/// <summary>Factura de anticipo del proveedor. Amount es el total del comprobante (con IGV si es gravado).</summary>
public sealed record PurchaseAdvanceRequest(string Series, string Number, DateOnly IssueDate, DateOnly? DueDate, DateOnly? PostingDate, decimal Amount, string? Affectation = null, decimal? Igv = null, string? DetractionCode = null);
public sealed record ReversePurchaseRequest(string Reason);
public sealed record PurchaseInvoiceLineDto(int LineNo, string ItemCode, string Description, decimal Quantity, decimal NetAmount, string Affectation);
public sealed record PurchaseInvoiceDto(Guid Id, Guid OrderId, string OrderNumber, string DocTypeCode, string Number, Guid PartnerId, string PartnerName, string? PartnerDocNumber,
    DateOnly IssueDate, DateOnly DueDate, DateOnly PostingDate, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, string JournalNumber,
    bool IsReversed, IReadOnlyList<PurchaseInvoiceLineDto> Lines, bool IsAdvance = false, decimal AdvanceTotal = 0, string CurrencyCode = "PEN", decimal ExchangeRate = 1);
/// <summary>Motivos de nota de proveedor. Return y Discount son notas de crédito (07); PriceIncrease, de débito (08).</summary>
public static class SupplierNoteReasons
{
    public const string Return = "return", Discount = "discount", PriceIncrease = "price_increase";
    public static readonly IReadOnlyList<string> All = [Return, Discount, PriceIncrease];
}
/// <param name="Quantity">Devolución: cantidad devuelta.</param>
/// <param name="Amount">Rebaja o aumento de precio: importe sin IGV.</param>
public sealed record SupplierNoteLineInput(int LineNo, decimal? Quantity, decimal? Amount);
/// <param name="Igv">IGV que muestra la nota; si difiere del calculado en más de 1.00 se rechaza.</param>
public sealed record SupplierNoteRequest(string Reason, string Series, string Number, DateOnly IssueDate, DateOnly? PostingDate, string? Description, decimal? Igv,
    IReadOnlyList<SupplierNoteLineInput> Lines);
public sealed record SupplierNoteDto(Guid Id, Guid InvoiceId, string DocTypeCode, string Number, string Reason, DateOnly IssueDate, decimal Taxable, decimal Exempt,
    decimal Unaffected, decimal Igv, decimal Total, string JournalNumber, string? InventoryNumber, bool IsReversed);

/// <summary>Comprobantes de un gasto sin orden de compra (tabla 10 de SUNAT).</summary>
public static class ExpenseDocTypes
{
    public const string Fees = "02";
    public static readonly IReadOnlyList<string> All = ["01", "02", "03", "12", "14"];
    public static bool GivesTaxCredit(string code) => code is "01" or "14";
}
/// <param name="Amount">Factura y servicios: importe sin IGV. Boleta, ticket y honorarios: total del comprobante.</param>
/// <param name="Taxed">Factura y servicios: si está gravado con IGV.</param>
public sealed record ExpenseRequest(Guid PartnerId, string DocTypeCode, string Series, string Number, DateOnly IssueDate, DateOnly? DueDate, DateOnly? PostingDate,
    string AccountCode, string Description, decimal Amount, bool Taxed, decimal? Igv, bool WithholdingSuspended, string? DetractionCode = null, decimal? ReferenceValue = null,
    FreightAllocation? Freight = null);
/// <summary>Flete, seguro u otro costo vinculado: se suma al costo de la mercadería de las recepciones indicadas.</summary>
/// <param name="Basis">"value" (por el valor recibido) o "quantity" (por la cantidad).</param>
public sealed record FreightAllocation(IReadOnlyList<Guid> ReceiptIds, string Basis = FreightBasis.Value);
public static class FreightBasis
{
    public const string Value = "value", Quantity = "quantity";
}
public sealed record AllocatableReceipt(Guid Id, string Number, DateOnly Date, string SupplierName, string OrderNumber, decimal Amount);
public sealed record ExpenseDto(Guid Id, string DocTypeCode, string Number, string PartnerName, DateOnly IssueDate, DateOnly DueDate, string AccountCode, string Description,
    decimal Base, decimal Igv, decimal Total, decimal Withholding, string JournalNumber, bool IsReversed, string? InventoryNumber = null);

public sealed record PurchaseSetupItem(string Key, string? CurrentValue, string SuggestedValue, string Source);
public sealed record PurchaseSetupStatus(bool Complete, IReadOnlyList<PurchaseSetupItem> Items);

/// <summary>Comprobantes de compra anotados en un mes (por fecha de registro). No incluye recibos por honorarios, boletas ni tickets.</summary>
public interface IPurchaseRegister
{
    Task<IReadOnlyList<NovaERP.BuildingBlocks.RegisterDocument>> DocumentsAsync(Npgsql.NpgsqlConnection c, int year, int month, CancellationToken ct = default);
    /// <summary>Boletas y tickets del mes que quedan fuera del registro.</summary>
    Task<int> WithoutCreditAsync(Npgsql.NpgsqlConnection c, int year, int month, CancellationToken ct = default);
}
