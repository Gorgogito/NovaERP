namespace NovaERP.BuildingBlocks;

/// <summary>Fecha de negocio en Perú (UTC−5, sin horario de verano). No depende de las zonas horarias del servidor.</summary>
public static class PeruTime
{
    public static DateOnly Today => DateOf(DateTimeOffset.UtcNow);
    public static DateOnly DateOf(DateTimeOffset instant) => DateOnly.FromDateTime(instant.UtcDateTime.AddHours(-5));
}
