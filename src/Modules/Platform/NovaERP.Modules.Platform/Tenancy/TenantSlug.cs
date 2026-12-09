using System.Text.RegularExpressions;

namespace NovaERP.Modules.Platform.Tenancy;

/// <summary>
/// Identificador corto de un cliente (tenant). Se usa para derivar el nombre de su base de datos,
/// por eso es muy restrictivo: minúsculas, dígitos y guion bajo, empieza con letra, 3 a 30 caracteres.
/// </summary>
internal readonly partial record struct TenantSlug
{
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
        { "postgres", "template0", "template1", "control", "admin", "public", "novaerp", "system" };

    public string Value { get; }
    public string DatabaseName => "novaerp_t_" + Value;

    private TenantSlug(string value) => Value = value;

    public static bool TryCreate(string? raw, out TenantSlug slug)
    {
        slug = default;
        if (raw is null || !Pattern().IsMatch(raw) || Reserved.Contains(raw)) return false;
        slug = new TenantSlug(raw);
        return true;
    }

    public static TenantSlug Parse(string? raw)
        => TryCreate(raw, out var s) ? s
           : throw new ArgumentException("Identificador de cliente inválido: use 3-30 caracteres [a-z0-9_], empezando con letra, y no un nombre reservado.", nameof(raw));

    [GeneratedRegex("^[a-z][a-z0-9_]{2,29}$")]
    private static partial Regex Pattern();

    public override string ToString() => Value;
}
