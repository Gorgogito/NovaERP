using Npgsql;

namespace NovaERP.Modules.Inventory.Contracts;

public static class InventoryPermissions
{
    public const string Read = "inventory.read";
    public const string Manage = "inventory.manage";       // almacenes
    public const string Post = "inventory.post";           // registrar movimientos
    public static readonly IReadOnlyList<string> All = [Read, Manage, Post];
}

public static class MovementKinds
{
    public const string Receipt = "receipt", Issue = "issue", Transfer = "transfer", AdjustmentIn = "adjustment_in", AdjustmentOut = "adjustment_out", Reversal = "reversal";
    /// <summary>Cambia el valor del stock sin mover cantidad (nota de proveedor por precio). Solo lo registran otros módulos.</summary>
    public const string ValueAdjustment = "value_adjustment";
    /// <summary>Tipos que el usuario puede registrar (la reversa tiene su propia operación).</summary>
    public static readonly IReadOnlyList<string> Postable = [Receipt, Issue, Transfer, AdjustmentIn, AdjustmentOut];
}

/// <param name="Establishment">Código del establecimiento anexo en el RUC (4 dígitos; 0000 domicilio fiscal, 9999 de un tercero).</param>
public sealed record WarehouseDto(Guid Id, string Code, string Name, bool IsActive, string Establishment = "0000");
public sealed record SaveWarehouseRequest(string Code, string Name, bool IsActive, string? Establishment = null);

/// <param name="ToWarehouseId">Solo en transferencias (destino).</param>
/// <param name="UnitCost">Obligatorio en entradas y ajustes positivos; no se admite en salidas (se valoran al costo promedio).</param>
/// <param name="ValueDelta">En entradas: valor exacto de la línea (evita diferencias de céntimos por redondear el costo unitario).
/// En ajustes de valor: importe del ajuste (con signo) que corresponde a Quantity unidades; solo se aplica a las que sigan en stock.</param>
public sealed record MovementLineDraft(Guid ItemId, Guid WarehouseId, decimal Quantity, decimal? UnitCost = null, Guid? ToWarehouseId = null, decimal? ValueDelta = null);
public sealed record MovementDraft(string Kind, DateOnly Date, string? Reason, string SourceType, string? SourceRef, IReadOnlyList<MovementLineDraft> Lines);
public sealed record PostedLine(Guid ItemId, Guid WarehouseId, decimal QuantityDelta, decimal ValueDelta, decimal UnitCost);
public sealed record PostedMovement(Guid Id, string Number, IReadOnlyList<PostedLine> Lines);
public sealed record MovementResult(PostedMovement? Movement, string? Error) { public bool Ok => Movement is not null; }

public sealed record CreateMovementRequest(string Kind, DateOnly Date, string? Reason, string? Reference, IReadOnlyList<MovementLineDraft> Lines);
public sealed record ReverseMovementRequest(DateOnly? Date, string? Reason);

public sealed record MovementLineDto(int LineNo, Guid ItemId, string ItemCode, string ItemName, Guid WarehouseId, string WarehouseCode, decimal QuantityDelta, decimal ValueDelta, decimal UnitCost);
public sealed record MovementDto(Guid Id, string Number, string Kind, DateOnly Date, string? Reason, string SourceType, string? SourceRef, Guid? ReversesId, bool IsReversed, IReadOnlyList<MovementLineDto> Lines);
public sealed record MovementSummary(Guid Id, string Number, string Kind, DateOnly Date, string? Reason, bool IsReversed);

public sealed record StockRow(Guid ItemId, string ItemCode, string ItemName, Guid WarehouseId, string WarehouseCode, decimal Quantity, decimal Value, decimal AverageCost);
public sealed record KardexRow(DateOnly Date, string Number, string Kind, decimal QuantityIn, decimal QuantityOut, decimal UnitCost, decimal ValueDelta, decimal BalanceQuantity, decimal BalanceValue);
public sealed record KardexDto(Guid ItemId, string ItemCode, string ItemName, Guid WarehouseId, string WarehouseCode, decimal OpeningQuantity, decimal OpeningValue, IReadOnlyList<KardexRow> Rows, decimal ClosingQuantity, decimal ClosingValue);

/// <summary>
/// Puerto para que ventas, compras, producción… muevan stock. Se invoca con la conexión y transacción del documento de origen:
/// el movimiento y el documento se confirman o revierten juntos. Devuelve el valor (costo) de cada línea, p. ej. para el costo de ventas.
/// </summary>
public sealed record StockLedgerRow(long Id, Guid MovementId, string MovementNumber, string Kind, string SourceType, Guid? ReversesId, DateOnly Date,
    Guid ItemId, string Establishment, decimal Quantity, decimal Value, decimal UnitCost);
public sealed record StockOpening(Guid ItemId, string Establishment, decimal Quantity, decimal Value);
public sealed record StockLedger(IReadOnlyList<StockOpening> Openings, IReadOnlyList<StockLedgerRow> Rows);

/// <summary>Kardex de un mes por artículo y establecimiento, para los libros de inventario permanente.</summary>
public interface IStockBook
{
    Task<StockLedger> LedgerAsync(NpgsqlConnection connection, int year, int month, CancellationToken ct = default);
}

/// <summary>Comprobante que sustenta un movimiento de stock.</summary>
/// <param name="EntryNumber">Asiento del documento (CUO).</param>
/// <param name="Operation">Tabla 12 de SUNAT.</param>
public sealed record StockDocument(Guid MovementId, string DocType, string Series, string Number, string? EntryNumber, string Operation);

/// <summary>Lo implementa cada módulo cuyos documentos mueven stock.</summary>
public interface IStockDocumentSource
{
    Task<IReadOnlyList<StockDocument>> DocumentsAsync(NpgsqlConnection connection, IReadOnlyCollection<Guid> movementIds, CancellationToken ct = default);
}

public interface IInventoryPosting
{
    Task<MovementResult> PostAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, MovementDraft draft, Guid? userId, CancellationToken ct = default);
    /// <summary>Deshace exactamente un movimiento (cantidad y valor).</summary>
    Task<MovementResult> ReverseAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid movementId, DateOnly date, string? reason, Guid? userId, CancellationToken ct = default);
}
