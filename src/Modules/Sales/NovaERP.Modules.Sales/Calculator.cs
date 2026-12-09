using NovaERP.Modules.Sales.Contracts;

namespace NovaERP.Modules.Sales;

public readonly record struct CalcLine(decimal Quantity, decimal UnitPrice, decimal DiscountPct, string Affectation);
public sealed record Totals(IReadOnlyList<decimal> LineNets, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total);

/// <summary>Cálculo de importes del documento (precios sin IGV). Redondeo comercial a 2 decimales.</summary>
public static class SalesCalculator
{
    private static decimal R2(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero);

    public static decimal LineNet(CalcLine l) => R2(l.Quantity * l.UnitPrice * (1 - l.DiscountPct / 100m));

    /// <summary>El IGV se calcula sobre la base imponible total (no línea por línea), como se declara.</summary>
    public static Totals Compute(IReadOnlyList<CalcLine> lines, decimal igvRate)
    {
        var nets = lines.Select(LineNet).ToList();
        decimal taxable = 0, exempt = 0, unaffected = 0;
        for (var i = 0; i < lines.Count; i++)
            switch (lines[i].Affectation)
            {
                case TaxAff.Taxed: taxable += nets[i]; break;
                case TaxAff.Exempt: exempt += nets[i]; break;
                default: unaffected += nets[i]; break;
            }
        var igv = R2(taxable * igvRate);
        return new(nets, taxable, exempt, unaffected, igv, taxable + exempt + unaffected + igv);
    }
}

public static class TaxAff { public const string Taxed = "taxed", Exempt = "exempt", Unaffected = "unaffected"; }

/// <summary>Reglas de forma de un pedido o cotización (sin base de datos).</summary>
public static class OrderRules
{
    public const int MaxLines = 200;

    public static string? Validate(SaveOrderRequest r, bool creating)
    {
        if (creating && r.DocType is not (SalesDocTypes.Quotation or SalesDocTypes.Order)) return "Tipo de documento inválido (quotation u order).";
        if (r.PartnerId == Guid.Empty) return "Indique el cliente.";
        if (r.IssueDate.Year < 2000 || r.IssueDate > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) return "Fecha de emisión inválida (no puede ser futura).";
        if (r.ValidUntil is { } v && v < r.IssueDate) return "La vigencia no puede ser anterior a la emisión.";
        if (r.Notes is { Length: > 1000 }) return "Las notas son demasiado largas.";
        if (r.Lines is null || r.Lines.Count == 0) return "Agregue al menos una línea.";
        if (r.Lines.Count > MaxLines) return $"Máximo {MaxLines} líneas.";
        for (var i = 0; i < r.Lines.Count; i++)
        {
            var l = r.Lines[i]; var n = i + 1;
            if (l.ItemId == Guid.Empty) return $"Línea {n}: falta el artículo.";
            if (l.Quantity <= 0 || decimal.Round(l.Quantity, 4) != l.Quantity || l.Quantity > 99_999_999m) return $"Línea {n}: cantidad inválida (mayor que 0, hasta 4 decimales).";
            if (l.UnitPrice is { } p && (p < 0 || decimal.Round(p, 4) != p || p > 99_999_999m)) return $"Línea {n}: precio inválido (no negativo, hasta 4 decimales).";
            if (l.DiscountPct is < 0 or > 100 || decimal.Round(l.DiscountPct, 2) != l.DiscountPct) return $"Línea {n}: descuento inválido (0 a 100, 2 decimales).";
        }
        return null;
    }
}
