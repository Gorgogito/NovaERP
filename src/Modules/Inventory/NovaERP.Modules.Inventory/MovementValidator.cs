using NovaERP.Modules.Inventory.Contracts;

namespace NovaERP.Modules.Inventory;

/// <summary>Reglas puras de forma de un movimiento (sin base de datos).</summary>
public static class MovementValidator
{
    public const int MaxLines = 500;

    public static IReadOnlyList<string> Validate(MovementDraft d)
    {
        var errors = new List<string>();
        var adjustment = d.Kind == MovementKinds.ValueAdjustment;
        if (!adjustment && !MovementKinds.Postable.Contains(d.Kind)) { errors.Add($"Tipo de movimiento inválido. Use: {string.Join(", ", MovementKinds.Postable)}."); return errors; }
        if (d.Date.Year < 2000 || d.Date > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) errors.Add("Fecha fuera de rango (no puede ser futura).");
        if (d.Reason is { Length: > 500 }) errors.Add("El motivo es demasiado largo.");
        if (d.Kind is MovementKinds.AdjustmentIn or MovementKinds.AdjustmentOut && string.IsNullOrWhiteSpace(d.Reason)) errors.Add("Un ajuste requiere el motivo.");
        if (d.Lines is null || d.Lines.Count == 0) { errors.Add("El movimiento requiere al menos una línea."); return errors; }
        if (d.Lines.Count > MaxLines) { errors.Add($"Máximo {MaxLines} líneas."); return errors; }

        var needsCost = d.Kind is MovementKinds.Receipt or MovementKinds.AdjustmentIn;
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i]; var n = i + 1;
            if (l.ItemId == Guid.Empty || l.WarehouseId == Guid.Empty) errors.Add($"Línea {n}: falta el artículo o el almacén.");
            if (l.Quantity <= 0) errors.Add($"Línea {n}: la cantidad debe ser mayor que cero.");
            else if (decimal.Round(l.Quantity, 4) != l.Quantity || l.Quantity > 99_999_999_999m) errors.Add($"Línea {n}: cantidad inválida (máximo 4 decimales).");
            if (adjustment)
            {
                if (l.UnitCost is not null || l.ToWarehouseId is not null || l.ValueDelta is not { } v || v == 0 || decimal.Round(v, 2) != v) errors.Add($"Línea {n}: indique solo el importe del ajuste (2 decimales).");
                continue;
            }
            if (l.ValueDelta is { } exact && (!needsCost || exact < 0 || decimal.Round(exact, 2) != exact)) errors.Add($"Línea {n}: el valor exacto solo se admite en entradas, con 2 decimales.");
            if (needsCost)
            {
                if (l.UnitCost is null or < 0) errors.Add($"Línea {n}: el costo unitario es obligatorio y no puede ser negativo.");
                else if (decimal.Round(l.UnitCost.Value, 6) != l.UnitCost || l.UnitCost > 99_999_999m) errors.Add($"Línea {n}: costo unitario inválido (máximo 6 decimales).");
            }
            else if (l.UnitCost is not null) errors.Add($"Línea {n}: las salidas se valoran al costo promedio; no indique costo.");

            if (d.Kind == MovementKinds.Transfer)
            {
                if (l.ToWarehouseId is null || l.ToWarehouseId == Guid.Empty) errors.Add($"Línea {n}: indique el almacén de destino.");
                else if (l.ToWarehouseId == l.WarehouseId) errors.Add($"Línea {n}: el destino debe ser distinto del origen.");
            }
            else if (l.ToWarehouseId is not null) errors.Add($"Línea {n}: el almacén de destino solo aplica a transferencias.");
        }
        return errors;
    }
}
