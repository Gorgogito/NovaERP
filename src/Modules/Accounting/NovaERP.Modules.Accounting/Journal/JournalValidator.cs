using NovaERP.Modules.Accounting.Contracts;

namespace NovaERP.Modules.Accounting.Journal;

/// <summary>Reglas puras de un asiento (sin base de datos): partida doble, montos y forma.</summary>
public static class JournalValidator
{
    public const int MaxLines = 500;

    public static IReadOnlyList<string> Validate(JournalEntryDraft d)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(d.Description) || d.Description.Length > 500) errors.Add("La glosa es obligatoria (máx. 500 caracteres).");
        if (d.Date.Year is < 2000 or > 2100) errors.Add("Fecha fuera de rango.");
        if (d.Lines is null || d.Lines.Count < 2) { errors.Add("Un asiento requiere al menos 2 líneas."); return errors; }
        if (d.Lines.Count > MaxLines) { errors.Add($"Máximo {MaxLines} líneas por asiento."); return errors; }

        decimal debit = 0, credit = 0;
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            var n = i + 1;
            if (string.IsNullOrWhiteSpace(l.AccountCode)) errors.Add($"Línea {n}: falta la cuenta.");
            if (l.Debit < 0 || l.Credit < 0) errors.Add($"Línea {n}: los importes no pueden ser negativos.");
            else if ((l.Debit > 0) == (l.Credit > 0)) errors.Add($"Línea {n}: debe tener importe en el debe o en el haber, y solo en uno.");
            if (HasMoreThanTwoDecimals(l.Debit) || HasMoreThanTwoDecimals(l.Credit)) errors.Add($"Línea {n}: los importes admiten máximo 2 decimales.");
            if (Math.Abs(l.Debit) > 9_999_999_999_999m || Math.Abs(l.Credit) > 9_999_999_999_999m) errors.Add($"Línea {n}: importe fuera de rango.");
            if (l.Description is { Length: > 500 }) errors.Add($"Línea {n}: glosa demasiado larga.");
            if (l.ForeignCurrency is not null && (l.ForeignCurrency.Length != 3 || l.ForeignAmount is null or <= 0))
                errors.Add($"Línea {n}: moneda y monto originales inválidos.");
            debit += l.Debit; credit += l.Credit;
        }
        if (errors.Count == 0 && debit != credit) errors.Add($"El asiento no cuadra: debe {debit:0.00} ≠ haber {credit:0.00}.");
        return errors;
    }

    private static bool HasMoreThanTwoDecimals(decimal v) => decimal.Round(v, 2) != v;
}
