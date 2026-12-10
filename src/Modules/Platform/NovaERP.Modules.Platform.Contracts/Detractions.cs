using System.Globalization;
using NovaERP.BuildingBlocks;
using Npgsql;

namespace NovaERP.Modules.Platform.Contracts;

/// <summary>Grupo del SPOT: determina el monto mínimo y los datos que exige el comprobante.</summary>
public enum DetractionGroup { Annex1Goods, Goods, Service, CargoTransport }

/// <summary>Código del catálogo 54 de SUNAT con su tasa por defecto (en porcentaje).</summary>
public sealed record DetractionCode(string Code, string Name, decimal Percent, DetractionGroup Group)
{
    /// <summary>Tipo de operación del catálogo 51 que debe declarar la factura.</summary>
    public string OperationType => Code == Detractions.Fishing ? "1002" : Group == DetractionGroup.CargoTransport ? "1004" : "1001";
}

/// <summary>
/// Sistema de detracciones (SPOT): bienes de los anexos 1 y 2, servicios del anexo 3 y transporte de carga
/// (docs/adr/0017-detracciones.md). Las tasas, los montos mínimos y la UIT pueden cambiarse con parámetros con fecha de vigencia.
/// No incluye el transporte público de pasajeros (se paga por eje en el peaje).
/// </summary>
public static class Detractions
{
    public const string ThresholdKey = "spot.threshold";
    public const string TransportThresholdKey = "spot.threshold.transport";
    public const string UitKey = "spot.uit";
    public const decimal DefaultThreshold = 700m;
    public const decimal DefaultTransportThreshold = 400m;
    /// <summary>UIT 2026 (D.S. 301-2025-EF). Cada año hay que registrar la nueva en <c>spot.uit</c>.</summary>
    public const decimal DefaultUit = 5500m;
    public const string Fishing = "004";
    public const string Cargo = "027";

    public static readonly IReadOnlyList<DetractionCode> Codes =
    [
        new("001", "Azúcar y melaza de caña", 10, DetractionGroup.Annex1Goods), new("003", "Alcohol etílico", 10, DetractionGroup.Annex1Goods),
        // Reubicados en el anexo 1 (034) e incorporados (045) por la R.S. 086-2025/SUNAT.
        new("034", "Minerales metálicos no auríferos", 10, DetractionGroup.Annex1Goods), new("045", "Minerales de oro y sus concentrados gravados", 10, DetractionGroup.Annex1Goods),
        new("004", "Recursos hidrobiológicos", 4, DetractionGroup.Goods), new("005", "Maíz amarillo duro", 4, DetractionGroup.Goods),
        new("007", "Caña de azúcar", 10, DetractionGroup.Goods), new("008", "Madera", 4, DetractionGroup.Goods),
        new("009", "Arena y piedra", 10, DetractionGroup.Goods), new("010", "Residuos, subproductos, desechos y desperdicios", 15, DetractionGroup.Goods),
        new("011", "Bienes gravados por renuncia a la exoneración", 10, DetractionGroup.Goods), new("014", "Carnes y despojos comestibles", 4, DetractionGroup.Goods),
        new("016", "Aceite de pescado", 10, DetractionGroup.Goods), new("017", "Harina, polvo y pellets de pescado", 4, DetractionGroup.Goods),
        new("023", "Leche", 4, DetractionGroup.Goods), new("031", "Oro gravado con el IGV", 10, DetractionGroup.Goods),
        new("032", "Páprika y otros frutos", 10, DetractionGroup.Goods),
        new("035", "Bienes exonerados del IGV", 1.5m, DetractionGroup.Goods), new("036", "Oro y minerales metálicos exonerados", 1.5m, DetractionGroup.Goods),
        new("039", "Minerales no metálicos", 10, DetractionGroup.Goods), new("041", "Plomo", 15, DetractionGroup.Goods),
        new("012", "Intermediación laboral y tercerización", 12, DetractionGroup.Service), new("019", "Arrendamiento de bienes", 10, DetractionGroup.Service),
        new("020", "Mantenimiento y reparación de bienes muebles", 12, DetractionGroup.Service), new("021", "Movimiento de carga", 10, DetractionGroup.Service),
        new("022", "Otros servicios empresariales", 12, DetractionGroup.Service), new("024", "Comisión mercantil", 10, DetractionGroup.Service),
        new("025", "Fabricación de bienes por encargo", 10, DetractionGroup.Service), new("026", "Transporte de personas", 10, DetractionGroup.Service),
        new("030", "Contratos de construcción", 4, DetractionGroup.Service), new("037", "Demás servicios gravados con el IGV", 12, DetractionGroup.Service),
        new("044", "Beneficio de minerales metálicos", 12, DetractionGroup.Service),
        new("027", "Transporte de bienes por vía terrestre", 4, DetractionGroup.CargoTransport),
    ];

    public static DetractionCode? Find(string? code) => Codes.FirstOrDefault(c => c.Code == code);

    /// <summary>Comprueba que estén los datos que el código exige en la factura, y solo esos. Devuelve el motivo del rechazo.</summary>
    public static string? CheckDetails(DetractionCode? code, HydrobiologicalData? fishing, CargoTransportData? cargo, int lineCount)
    {
        var needsFishing = code?.Code == Fishing;
        var needsCargo = code?.Code == Cargo;
        if (fishing is not null && !needsFishing) return "Los datos de la embarcación solo corresponden al código 004.";
        if (cargo is not null && !needsCargo) return "Los datos del transporte solo corresponden al código 027.";
        if (needsFishing && fishing is null) return "Indique la embarcación, la especie, la cantidad y la descarga.";
        if (needsCargo && cargo is null) return "Indique el origen, el destino, el detalle del viaje y los valores referenciales.";
        if ((needsFishing || needsCargo) && lineCount != 1) return "Con este código la factura admite una sola línea: emita un comprobante por especie o por servicio.";
        // Longitudes, decimales y caracteres según las reglas de validación de SUNAT (hoja Factura2_0).
        static bool Text(string? v, int max, int min = 1) => !string.IsNullOrWhiteSpace(v) && v.Length >= min && v.Length <= max && !v.Any(char.IsControl);
        static bool Money(decimal v) => v > 0 && decimal.Round(v, 2) == v;
        static bool Ubigeo(string? v) => v is { Length: 6 } && v.All(char.IsAsciiDigit);
        if (fishing is { } f)
        {
            if (!Text(f.VesselPlate, 15) || !Text(f.VesselName, 100) || !Text(f.Species, 100) || !Text(f.UnloadingPlace, 100))
                return "Complete la matrícula, el nombre de la embarcación, la especie y el lugar de descarga sin exceder su longitud.";
            if (!Money(f.Quantity)) return "La cantidad de la especie debe ser mayor que cero, con dos decimales como máximo.";
        }
        if (cargo is { } t)
        {
            if (!Ubigeo(t.OriginUbigeo) || !Ubigeo(t.DestinationUbigeo)) return "El ubigeo de origen y de destino tiene 6 dígitos.";
            if (!Text(t.OriginAddress, 200, 3) || !Text(t.DestinationAddress, 200, 3) || !Text(t.TripDetail, 500, 3))
                return "Complete las direcciones y el detalle del viaje sin exceder su longitud.";
            if (!Money(t.ServiceReferenceValue) || !Money(t.EffectiveLoadReferenceValue) || !Money(t.NominalLoadReferenceValue))
                return "Los tres valores referenciales deben ser mayores que cero, con dos decimales como máximo.";
        }
        return null;
    }

    /// <summary>
    /// Tasa e importe a depositar (en soles enteros) de una operación. Devuelve el motivo si no corresponde.
    /// En el transporte de carga se toma el mayor entre el importe y el valor referencial.
    /// </summary>
    public static async Task<(decimal Percent, decimal Amount, string? Error)> ComputeAsync(IParameters parameters, NpgsqlConnection c, string code, decimal total, DateOnly date,
        CancellationToken ct, decimal referenceValue = 0)
    {
        if (Find(code) is not { } item) return (0, 0, "Código de detracción no admitido.");
        async Task<decimal> Number(string key, decimal fallback) =>
            await parameters.GetAsync(c, key, date, ct) is { } p && decimal.TryParse(p.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : fallback;
        var threshold = item.Group switch
        {
            DetractionGroup.Annex1Goods => await Number(UitKey, DefaultUit) / 2,
            DetractionGroup.CargoTransport => await Number(TransportThresholdKey, DefaultTransportThreshold),
            _ => await Number(ThresholdKey, DefaultThreshold),
        };
        var amountBase = item.Group == DetractionGroup.CargoTransport ? Math.Max(total, referenceValue) : total;
        if (amountBase <= threshold) return (0, 0, $"La detracción de este código solo se aplica a importes mayores a {threshold.ToString("0.00", CultureInfo.InvariantCulture)}.");
        var percent = await Number($"spot.rate.{code}", item.Percent);
        return (percent, decimal.Round(amountBase * percent / 100m, 0, MidpointRounding.AwayFromZero), null);
    }
}
