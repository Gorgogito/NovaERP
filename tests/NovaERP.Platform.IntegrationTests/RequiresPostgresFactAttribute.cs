namespace NovaERP.Platform.IntegrationTests;

/// <summary>
/// Prueba que necesita un PostgreSQL real. Variable de entorno NOVAERP_TEST_PG = cadena de conexión
/// a una base de control desechable (el usuario debe poder crear bases). Sin ella, la prueba se omite
/// con un mensaje explícito (en el CI siempre está definida).
/// </summary>
public sealed class RequiresPostgresFactAttribute : FactAttribute
{
    public const string EnvVar = "NOVAERP_TEST_PG";
    public static string? ConnectionString => Environment.GetEnvironmentVariable(EnvVar);

    public RequiresPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
            Skip = $"Defina {EnvVar} para ejecutar las pruebas con PostgreSQL real.";
    }
}
