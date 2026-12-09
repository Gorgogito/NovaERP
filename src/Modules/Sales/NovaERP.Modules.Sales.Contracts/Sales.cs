namespace NovaERP.Modules.Sales.Contracts;

public static class SalesPermissions
{
    public const string Read = "sales.read";
    public const string Manage = "sales.manage";        // crear, editar, cancelar, convertir
    public const string Confirm = "sales.confirm";      // confirmar pedidos
    public const string Invoice = "sales.invoice";      // emitir comprobantes
    public const string Setup = "sales.setup";          // cuentas contables e IGV
    public static readonly IReadOnlyList<string> All = [Read, Manage, Confirm, Invoice, Setup];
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

    public static readonly IReadOnlyDictionary<string, (string Value, string Source)> Defaults = new Dictionary<string, (string, string)>
    {
        [IgvRate] = ("0.18", "Tasa del IGV 18% (16% IGV + 2% IPM) según la Ley del IGV e ISC — verificar vigencia"),
        [Receivable] = ("121", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [RevenueGoods] = ("701", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [RevenueServices] = ("704", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [Igv] = ("4011", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [Cogs] = ("691", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
        [Inventory] = ("201", "Plantilla inicial NovaERP (PCGE) — validar con contador"),
    };
}

public sealed record OrderLineInput(Guid ItemId, Guid? WarehouseId, decimal Quantity, decimal? UnitPrice, decimal DiscountPct);
public sealed record SaveOrderRequest(string? DocType, Guid PartnerId, DateOnly IssueDate, DateOnly? ValidUntil, string? Notes, IReadOnlyList<OrderLineInput> Lines);

public sealed record OrderLineDto(int LineNo, Guid ItemId, string ItemCode, string Description, string UomCode, Guid? WarehouseId, string Kind,
    decimal Quantity, decimal UnitPrice, decimal DiscountPct, string Affectation, decimal NetAmount);
public sealed record OrderDto(Guid Id, string Number, string DocType, string Status, Guid PartnerId, string PartnerName, string PartnerDocType, string? PartnerDocNumber,
    DateOnly IssueDate, DateOnly? ValidUntil, string? Notes, Guid? QuotationId, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal IgvRate, decimal Total,
    Guid? ApprovalRequestId, Guid? InvoiceId, IReadOnlyList<OrderLineDto> Lines);
public sealed record OrderSummary(Guid Id, string Number, string DocType, string Status, string PartnerName, DateOnly IssueDate, decimal Total);

public sealed record InvoiceRequest(string SeriesCode, DateOnly? IssueDate, DateOnly? DueDate);
public sealed record InvoiceLineDto(int LineNo, string ItemCode, string Description, decimal Quantity, decimal UnitPrice, decimal DiscountPct, string Affectation, decimal NetAmount, decimal CostValue);
public sealed record InvoiceDto(Guid Id, string Number, Guid OrderId, string OrderNumber, string PartnerName, string PartnerDocType, string? PartnerDocNumber, DateOnly IssueDate, DateOnly DueDate,
    decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, decimal CostOfSales, string? JournalNumber, string? InventoryNumber, IReadOnlyList<InvoiceLineDto> Lines);
public sealed record InvoiceSummary(Guid Id, string Number, string PartnerName, DateOnly IssueDate, decimal Total);

public sealed record SetupItem(string Key, string? CurrentValue, string SuggestedValue, string SuggestedSource);
public sealed record SetupStatus(bool Complete, IReadOnlyList<SetupItem> Items);
