using Npgsql;

namespace NovaERP.Modules.Treasury.Contracts;

public static class OpenItemKinds
{
    public const string Receivable = "receivable";   // por cobrar
    public const string Payable = "payable";         // por pagar
}

/// <summary>Documento que genera una cuenta por cobrar o por pagar.</summary>
/// <param name="AccountCode">Cuenta de control que el cobro o pago cancelará.</param>
public sealed record OpenItemDraft(Guid SourceId, string Kind, Guid PartnerId, string PartnerName, string DocType, string Number,
    DateOnly IssueDate, DateOnly DueDate, decimal Amount, string AccountCode);

/// <summary>Documento que modifica el saldo de otro (nota de crédito: importe negativo; de débito: positivo).</summary>
public sealed record AdjustmentDraft(Guid SourceId, Guid TargetSourceId, string DocType, string Number, DateOnly Date, decimal Amount);

/// <summary>
/// Puerto para que ventas y compras mantengan las cuentas por cobrar y por pagar. Se invoca dentro de la transacción del documento.
/// </summary>
public interface IOpenItems
{
    Task AddAsync(NpgsqlConnection c, NpgsqlTransaction tx, OpenItemDraft item, CancellationToken ct = default);
    Task AdjustAsync(NpgsqlConnection c, NpgsqlTransaction tx, AdjustmentDraft adjustment, CancellationToken ct = default);
    /// <summary>Deja sin efecto el documento (o ajuste) generado por ese origen.</summary>
    Task CancelAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default);
    /// <summary>Importe ya cobrado o pagado contra el documento.</summary>
    Task<decimal> AppliedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default);
    /// <summary>Bloquea o libera nuevos cobros/pagos (p. ej. mientras se tramita una anulación).</summary>
    Task SetHoldAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, bool hold, CancellationToken ct = default);
}
