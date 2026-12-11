using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Platform.Udf;

internal sealed class UdfValidator : IUdfValidator
{
    public const int MaxTextLength = 500;

    public async Task<UdfValidationResult> ValidateAsync(DbConnection connection, string entity,
        IReadOnlyDictionary<string, JsonElement>? input, CancellationToken ct = default)
    {
        var defs = await UdfStore.ActiveAsync((Npgsql.NpgsqlConnection)connection, entity, ct);
        return Validate(defs, input);
    }

    /// <summary>Lógica pura (sin base de datos): fácil de probar.</summary>
    public static UdfValidationResult Validate(IReadOnlyList<UdfDefinitionDto> defs, IReadOnlyDictionary<string, JsonElement>? input)
    {
        var errors = new List<string>();
        var values = new Dictionary<string, object?>();
        var given = (input ?? new Dictionary<string, JsonElement>())
            .GroupBy(kv => kv.Key.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Last().Value);
        var byKey = defs.ToDictionary(d => d.Key);

        foreach (var key in given.Keys.Where(k => !byKey.ContainsKey(k)))
            errors.Add($"Campo desconocido o inactivo: '{key}'.");

        foreach (var d in defs.OrderBy(d => d.SortOrder).ThenBy(d => d.Key))
        {
            if (!given.TryGetValue(d.Key, out var el) || IsEmpty(el))
            {
                if (d.Required) errors.Add($"'{d.Label}' es obligatorio.");
                continue;
            }
            var (ok, value, why) = Convert(d, el);
            if (ok) values[d.Key] = value; else errors.Add($"'{d.Label}': {why}");
        }
        return new UdfValidationResult(values, errors, [.. byKey.Keys]);
    }

    private static bool IsEmpty(JsonElement e) =>
        e.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
        || (e.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(e.GetString()));

    private static (bool Ok, object? Value, string Why) Convert(UdfDefinitionDto d, JsonElement e)
    {
        switch (d.DataType)
        {
            case "text":
                if (e.ValueKind != JsonValueKind.String) return (false, null, "debe ser texto.");
                var t = e.GetString()!.Trim();
                return t.Length > MaxTextLength ? (false, null, $"máximo {MaxTextLength} caracteres.") : (true, t, "");

            case "number":
                decimal n;
                if (e.ValueKind == JsonValueKind.Number) { if (!e.TryGetDecimal(out n)) return (false, null, "número fuera de rango."); }
                else if (e.ValueKind != JsonValueKind.String || !decimal.TryParse(e.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out n))
                    return (false, null, "debe ser un número.");
                return Math.Abs(n) > 1_000_000_000_000m ? (false, null, "número fuera de rango.") : (true, n, "");

            case "date":
                if (e.ValueKind != JsonValueKind.String || !DateOnly.TryParseExact(e.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    return (false, null, "debe ser una fecha con formato AAAA-MM-DD.");
                return (true, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "");

            case "boolean":
                return e.ValueKind is JsonValueKind.True or JsonValueKind.False ? (true, e.GetBoolean(), "") : (false, null, "debe ser verdadero o falso.");

            case "list":
                if (e.ValueKind != JsonValueKind.String) return (false, null, "debe ser una de las opciones.");
                var v = e.GetString()!.Trim();
                return d.Options is not null && d.Options.Contains(v) ? (true, v, "") : (false, null, "no es una de las opciones permitidas.");

            default: return (false, null, "tipo de campo no soportado.");
        }
    }
}
