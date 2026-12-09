namespace NovaERP.Modules.Inventory;

/// <summary>Saldo de un artículo en un almacén.</summary>
public readonly record struct StockBalance(decimal Quantity, decimal Value)
{
    public decimal AverageCost => Quantity == 0 ? 0 : Value / Quantity;
}

/// <summary>Efecto de una entrada o salida: nuevo saldo, valor movido (con signo) y costo unitario.</summary>
public readonly record struct CostResult(StockBalance Balance, decimal ValueDelta, decimal UnitCost);

/// <summary>Estrategia de costeo. Hoy solo existe el promedio ponderado; otras (p. ej. PEPS) se agregarían aquí.</summary>
public interface ICostingStrategy
{
    string Name { get; }
    CostResult Receive(StockBalance balance, decimal quantity, decimal unitCost);
    /// <summary>Devuelve null si no hay stock suficiente.</summary>
    CostResult? Issue(StockBalance balance, decimal quantity);
    /// <summary>Entrada por traslado: ingresa exactamente el valor que salió del origen.</summary>
    CostResult ReceiveValue(StockBalance balance, decimal quantity, decimal value);
}

public sealed class WeightedAverageCosting : ICostingStrategy
{
    public string Name => "weighted_average";

    private static decimal Round2(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero);

    public CostResult Receive(StockBalance b, decimal quantity, decimal unitCost)
        => ReceiveValue(b, quantity, Round2(quantity * unitCost));

    public CostResult ReceiveValue(StockBalance b, decimal quantity, decimal value)
        => new(new(b.Quantity + quantity, b.Value + value), value, quantity == 0 ? 0 : decimal.Round(value / quantity, 6, MidpointRounding.AwayFromZero));

    public CostResult? Issue(StockBalance b, decimal quantity)
    {
        if (quantity <= 0 || b.Quantity < quantity) return null;
        // Al sacar todo el stock se retira todo el valor: no quedan centavos residuales.
        var value = quantity == b.Quantity ? b.Value : Round2(quantity * b.Value / b.Quantity);
        return new(new(b.Quantity - quantity, b.Value - value), -value, decimal.Round(value / quantity, 6, MidpointRounding.AwayFromZero));
    }
}
