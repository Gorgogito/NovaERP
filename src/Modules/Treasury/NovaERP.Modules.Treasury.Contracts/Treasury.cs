using Npgsql;

namespace NovaERP.Modules.Treasury.Contracts;

public static class TreasuryPermissions
{
    public const string Read = "treasury.read";
    public const string Collect = "treasury.collect";       // cobros
    public const string Pay = "treasury.pay";               // pagos
    public const string Reverse = "treasury.reverse";
    public const string Reconcile = "treasury.reconcile";
    public const string Setup = "treasury.setup";           // cuentas de caja y bancos
    public static readonly IReadOnlyList<string> All = [Read, Collect, Pay, Reverse, Reconcile, Setup];
}

public sealed record SaveCashAccountRequest(string Code, string Name, string Kind, string LedgerCode, string? BankName, string? BankAccount, bool IsActive, string? CurrencyCode = null);
public sealed record CashAccountDto(Guid Id, string Code, string Name, string Kind, string LedgerCode, string? BankName, string? BankAccount, bool IsActive, string CurrencyCode = "PEN");
/// <param name="Amount">Importe original; Adjusted: notas; Applied: cobrado o pagado; Balance: saldo (negativo = saldo a favor del tercero).</param>
public sealed record OpenItemDto(Guid Id, Guid SourceId, string Kind, Guid PartnerId, string PartnerName, string DocType, string Number, DateOnly IssueDate, DateOnly DueDate,
    decimal Amount, decimal Adjusted, decimal Applied, decimal Balance, int DaysOverdue, bool OnHold, decimal WithholdingRate = 0, decimal DetractionPending = 0, string CurrencyCode = "PEN", decimal ExchangeRate = 1);
public sealed record AgingRow(Guid PartnerId, string PartnerName, decimal Current, decimal Days1To30, decimal Days31To60, decimal Days61To90, decimal Over90, decimal Total, string CurrencyCode = "PEN");
/// <param name="Amount">Importe del documento que se cancela.</param>
/// <param name="Retention">Retención de IGV: no entra o no sale de caja.</param>
/// <param name="Perception">Percepción de IGV: se cobra o se paga además del importe.</param>
/// <param name="Certificate">Número del comprobante de retención o de percepción del tercero. Si lo emite la empresa se genera solo.</param>
/// <param name="PerceptionRegime">Catálogo 22; solo cuando la empresa percibe (cobro). Sin indicar: 01, venta interna.</param>
public sealed record PaymentLineInput(Guid OpenItemId, decimal Amount, decimal Retention = 0, decimal Perception = 0, string? Certificate = null, string? PerceptionRegime = null,
    bool NoRetention = false);
/// <param name="AcceptNonDeductible">Confirma un pago en efectivo sobre el umbral de bancarización (pierde deducción y crédito fiscal).</param>
public sealed record PaymentRequest(DateOnly? Date, Guid AccountId, string Method, string? Reference, IReadOnlyList<PaymentLineInput> Lines, bool AcceptNonDeductible = false, decimal? ExchangeRate = null);
/// <summary>Ajuste por diferencia de cambio de los saldos en moneda extranjera a una fecha de cierre ya pasada.</summary>
public sealed record RevaluationRequest(DateOnly Date);
public sealed record RevaluationResult(DateOnly Date, string JournalNumber, string ReversalNumber, decimal Gain, decimal Loss);
/// <summary>Cuenta que recibe los saldos a favor de clientes al cierre; sin parámetro se usa la 4699.</summary>
public static class CustomerCreditAccounts { public const string Parameter = "sales.account.customer_credit", Default = "4699"; }
public sealed record ReclassificationRequest(DateOnly Date);
public sealed record ReclassificationResult(DateOnly Date, string JournalNumber, string ReversalNumber, decimal Total, int Documents);
public sealed record ReversePaymentRequest(string Reason);
public sealed record ImportStatementRequest(string Content);
public sealed record StatementImportResult(int Imported, int Duplicates, int Matched);
/// <param name="Amount">Positivo: entra; negativo: sale.</param>
public sealed record StatementLineDto(Guid Id, DateOnly Date, string Description, string? Reference, decimal Amount, Guid? PaymentId, string? PaymentNumber, string? DismissedReason);
public sealed record UnmatchedPayment(Guid Id, string Number, DateOnly Date, string PartnerName, string? Reference, decimal Amount);
public sealed record StatementView(IReadOnlyList<StatementLineDto> Lines, IReadOnlyList<UnmatchedPayment> Unmatched);
public sealed record MatchLineRequest(Guid PaymentId);
public sealed record DismissLineRequest(string Reason);
/// <summary>Percepción del IGV pagada en la aduana al importar (se acredita contra el IGV). No cancela ningún documento de proveedor.</summary>
public sealed record ImportPerceptionRequest(DateOnly? Date, Guid AccountId, string DamNumber, decimal Amount);
/// <summary>Pago de un tributo por pagar (cuenta 40) con cargo a una caja o banco; con la cuenta de detracciones sirve para pagar con esos fondos.</summary>
public sealed record TaxPaymentRequest(DateOnly? Date, Guid AccountId, string TaxAccount, decimal Amount, string? Reference);
/// <summary>Traspaso entre dos cajas o bancos en soles, p. ej. liberar fondos de la cuenta de detracciones a la operativa.</summary>
public sealed record TransferRequest(DateOnly? Date, Guid FromAccountId, Guid ToAccountId, decimal Amount, string? Reference);
public sealed record IgvRegimeStatus(bool RetentionAgent, bool PerceptionAgent, decimal RetentionRate, decimal RetentionThreshold);
/// <param name="Date">Fecha del extracto; null quita la conciliación.</param>
public sealed record ReconcileRequest(DateOnly? Date);
public sealed record PaymentSummary(Guid Id, string Number, string Kind, string Flow, DateOnly Date, Guid PartnerId, string PartnerName, Guid AccountId, string AccountName,
    string Method, string? Reference, decimal Amount, string JournalNumber, DateOnly? ReconciledOn, bool IsReversed, string? ElectronicNumber = null, string? ElectronicStatus = null, string CurrencyCode = "PEN", decimal ExchangeRate = 1);
public sealed record PaymentLineDto(Guid OpenItemId, string DocType, string Number, decimal Amount, decimal Retention = 0, decimal Perception = 0, string? Certificate = null);
public sealed record PaymentDto(Guid Id, string Number, string Kind, string Flow, DateOnly Date, Guid PartnerId, string PartnerName, Guid AccountId, string AccountName,
    string Method, string? Reference, decimal Amount, string JournalNumber, DateOnly? ReconciledOn, bool IsReversed, IReadOnlyList<PaymentLineDto> Lines,
    string? ElectronicNumber = null, string? ElectronicStatus = null, bool ReversalPending = false, string CurrencyCode = "PEN", decimal ExchangeRate = 1);
public sealed record AccountMovementsDto(decimal Opening, IReadOnlyList<PaymentSummary> Rows, decimal Closing);

/// <summary>Documento pendiente al empezar a usar el sistema. No genera venta, compra, IGV ni stock.</summary>
/// <param name="Date">Fecha del asiento de apertura.</param>
/// <param name="AccountCode">Cuenta de control (p. ej. 121 o 4212).</param>
/// <param name="CounterAccountCode">Cuenta de contrapartida de la apertura; vacío = 591.</param>
public sealed record OpeningDocumentRequest(DateOnly Date, string Kind, Guid PartnerId, string DocType, string Number, DateOnly IssueDate, DateOnly DueDate, decimal Amount,
    string AccountCode, string? CounterAccountCode);
/// <summary>Saldo de una cuenta de caja o banco al empezar.</summary>
public sealed record OpeningBalanceRequest(DateOnly Date, decimal Amount, string? CounterAccountCode);
public sealed record OpeningDto(Guid Id, DateOnly Date, Guid? AccountId, Guid? OpenItemId, decimal Amount, string JournalNumber, bool IsReversed);

public static class TreasuryParameters
{
    /// <summary>Obligaciones desde este importe se pagan con un medio de pago del sistema financiero.</summary>
    public const string BankingThreshold = "tax.banking_threshold";
    public const decimal DefaultBankingThreshold = 2000m;

    public const string RetentionRate = "tax.retention_rate", RetentionThreshold = "tax.retention_threshold";
    public const decimal DefaultRetentionRate = 0.03m, DefaultRetentionThreshold = 700m;
    /// <summary>Cuentas contables; sin ellas se usan 40114 y 40113, o la 4011 en las empresas con el plan anterior.</summary>
    public const string RetentionAccount = "tax.account.retention", PerceptionAccount = "tax.account.perception";
}

public static class OpenItemKinds
{
    public const string Receivable = "receivable";   // por cobrar
    public const string Payable = "payable";         // por pagar
}

/// <summary>Documento que genera una cuenta por cobrar o por pagar.</summary>
/// <param name="AccountCode">Cuenta de control que el cobro o pago cancelará.</param>
public sealed record OpenItemDraft(Guid SourceId, string Kind, Guid PartnerId, string PartnerName, string DocType, string Number,
    DateOnly IssueDate, DateOnly DueDate, decimal Amount, string AccountCode, string? PartyDocType = null, string? PartyDocNumber = null,
    decimal WithholdingRate = 0, string? WithholdingAccount = null, decimal DetractionAmount = 0, decimal PerceptionAmount = 0, string Currency = "PEN", decimal Rate = 1);

/// <summary>Documento que modifica el saldo de otro (nota de crédito: importe negativo; de débito: positivo).</summary>
/// <param name="PerceptionReduction">Percepción aún no cobrada que la nota quita del documento (ya incluida en <paramref name="Amount"/>).</param>
/// <param name="DetractionReduction">Detracción aún sin depositar que la nota quita del documento.</param>
public sealed record AdjustmentDraft(Guid SourceId, Guid TargetSourceId, string DocType, string Number, DateOnly Date, decimal Amount, decimal PerceptionReduction = 0, decimal DetractionReduction = 0);

/// <summary>Estado de percepción, detracción y retención de un documento por cobrar o pagar, para decidir qué ajusta una nota de crédito.</summary>
/// <param name="Gross">Importe vigente del documento (original más ajustes), sin descontar lo cobrado.</param>
/// <param name="Perception">Percepción incluida en el importe vigente.</param>
/// <param name="Detraction">Detracción vigente (soles enteros).</param>
/// <param name="DetractionDeposited">Detracción ya depositada.</param>
/// <param name="PerceptionCollected">Percepción cobrada al cobrar (cuando no iba en el comprobante).</param>
/// <param name="RetentionApplied">Retención del IGV ya aplicada por cobros o pagos.</param>
public sealed record OpenItemRegimes(decimal Balance, decimal Gross, decimal Perception, decimal Detraction, decimal DetractionDeposited, decimal PerceptionCollected, decimal RetentionApplied);

/// <param name="DueDate">Solo para documentos; un ajuste (nota) no tiene vencimiento.</param>
public sealed record DocumentReplacement(Guid SourceId, string DocType, string Number, DateOnly IssueDate, DateOnly? DueDate, string PartyName, string? PartyDocType, string? PartyDocNumber);

/// <summary>
/// Puerto para que ventas y compras mantengan las cuentas por cobrar y por pagar. Se invoca dentro de la transacción del documento.
/// </summary>
public interface IOpenItems
{
    Task AddAsync(NpgsqlConnection c, NpgsqlTransaction tx, OpenItemDraft item, CancellationToken ct = default);
    Task AdjustAsync(NpgsqlConnection c, NpgsqlTransaction tx, AdjustmentDraft adjustment, CancellationToken ct = default);
    /// <summary>El documento (o ajuste) de un origen pasa al que lo reemplaza, con sus cobros, y queda sin retener.</summary>
    Task ReplaceAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, DocumentReplacement replacement, CancellationToken ct = default);
    /// <summary>Deja sin efecto el documento (o ajuste) generado por ese origen.</summary>
    Task CancelAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default);
    /// <summary>Importe ya cobrado o pagado contra el documento.</summary>
    Task<decimal> AppliedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default);
    /// <summary>Saldo pendiente del documento (lo bloquea); null si no tiene saldo registrado.</summary>
    Task<decimal?> BalanceAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default);
    /// <summary>Percepción, detracción y retención del documento (lo bloquea); null si no tiene saldo registrado.</summary>
    Task<OpenItemRegimes?> RegimesAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default);
    /// <summary>Bloquea o libera nuevos cobros/pagos (p. ej. mientras se tramita una anulación).</summary>
    Task SetHoldAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, bool hold, CancellationToken ct = default);
}

/// <summary>Importaciones registradas con DAM; lo implementa Compras para que Tesorería no pague dos veces la misma percepción.</summary>
public interface IImportRegistry
{
    /// <summary>true si una importación vigente ya registró percepción para esa DAM (aduana-año-número).</summary>
    Task<bool> HasPerceptionAsync(NpgsqlConnection c, string damNumber, CancellationToken ct = default);
}
