namespace NovaERP.Modules.Purchasing;

/// <summary>Reparto de importes de una línea entre entregas y facturas parciales sin perder céntimos.</summary>
public static class PurchaseAmounts
{
    public static decimal R2(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero);

    public static decimal LineNet(decimal quantity, decimal unitPrice, decimal discountPct) => R2(quantity * unitPrice * (1 - discountPct / 100m));

    /// <summary>
    /// Importe de un parcial: el acumulado que corresponde a la cantidad total tratada, menos lo ya registrado.
    /// Así la suma de los parciales es exactamente el importe de la línea.
    /// </summary>
    public static decimal Partial(decimal lineNet, decimal lineQuantity, decimal quantityBefore, decimal amountBefore, decimal quantity)
    {
        var total = quantityBefore + quantity;
        var cumulative = total >= lineQuantity ? lineNet : R2(lineNet * total / lineQuantity);
        return cumulative - amountBefore;
    }
}
