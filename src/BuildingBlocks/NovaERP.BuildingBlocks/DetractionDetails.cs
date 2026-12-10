namespace NovaERP.BuildingBlocks;

/// <summary>Datos que SUNAT exige en la factura de recursos hidrobiológicos sujeta a detracción (operación 1002).</summary>
/// <param name="Quantity">Cantidad de la especie vendida, en toneladas métricas.</param>
public sealed record HydrobiologicalData(string VesselPlate, string VesselName, string Species, decimal Quantity, string UnloadingPlace, DateOnly UnloadingDate);

/// <summary>
/// Datos que SUNAT exige en la factura de transporte de carga sujeta a detracción (operación 1004). Los valores referenciales
/// salen de las tablas del MTC y los calcula quien emite: del servicio, sobre la carga efectiva y sobre la carga útil nominal.
/// </summary>
public sealed record CargoTransportData(string OriginUbigeo, string OriginAddress, string DestinationUbigeo, string DestinationAddress, string TripDetail,
    decimal ServiceReferenceValue, decimal EffectiveLoadReferenceValue, decimal NominalLoadReferenceValue);
