using System.Globalization;
using Npgsql;

namespace NovaERP.Modules.Platform.Contracts;

/// <summary>Código del catálogo 54 de SUNAT con su tasa por defecto (en porcentaje).</summary>
public sealed record DetractionCode(string Code, string Name, decimal Percent);

/// <summary>
/// Sistema de detracciones (SPOT), solo servicios (docs/contabilidad/criterios-contables.md, A3.6). Las tasas y el monto mínimo
/// pueden cambiarse con los parámetros <c>spot.rate.{código}</c> y <c>spot.threshold</c>, con fecha de vigencia.
/// Los bienes de los anexos 1 y 2 y el transporte de carga (valor referencial) no están soportados.
/// </summary>
public static class Detractions
{
    public const string ThresholdKey = "spot.threshold";
    public const decimal DefaultThreshold = 700m;

    public static readonly IReadOnlyList<DetractionCode> Services =
    [
        new("012", "Intermediación laboral y tercerización", 12), new("019", "Arrendamiento de bienes", 10),
        new("020", "Mantenimiento y reparación de bienes muebles", 12), new("021", "Movimiento de carga", 10),
        new("022", "Otros servicios empresariales", 12), new("024", "Comisión mercantil", 10),
        new("025", "Fabricación de bienes por encargo", 10), new("026", "Transporte de personas", 10),
        new("030", "Contratos de construcción", 4), new("037", "Demás servicios gravados con el IGV", 12),
    ];

    /// <summary>Tasa e importe a depositar (en soles enteros) de una operación. Devuelve el motivo si no corresponde.</summary>
    public static async Task<(decimal Percent, decimal Amount, string? Error)> ComputeAsync(IParameters parameters, NpgsqlConnection c, string code, decimal total, DateOnly date, CancellationToken ct)
    {
        if (Services.FirstOrDefault(s => s.Code == code) is not { } service) return (0, 0, "Código de detracción no admitido.");
        async Task<decimal> Number(string key, decimal fallback) =>
            await parameters.GetAsync(c, key, date, ct) is { } p && decimal.TryParse(p.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : fallback;
        var threshold = await Number(ThresholdKey, DefaultThreshold);
        if (total <= threshold) return (0, 0, $"La detracción solo se aplica a importes mayores a {threshold.ToString("0.00", CultureInfo.InvariantCulture)}.");
        var percent = await Number($"spot.rate.{code}", service.Percent);
        return (percent, decimal.Round(total * percent / 100m, 0, MidpointRounding.AwayFromZero), null);
    }
}
