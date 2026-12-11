using System.Data.Common;
using System.Text.Json;

namespace NovaERP.Modules.Platform.Contracts;

/// <summary>Resultado de validar los valores de campos de usuario de una entidad.</summary>
/// <param name="Values">Valores normalizados, listos para guardar en la columna jsonb "udf" (claves en minúscula).</param>
/// <param name="ActiveKeys">Claves activas de la entidad: al actualizar solo se reemplazan estas; los valores de campos desactivados se conservan.</param>
public sealed record UdfValidationResult(IReadOnlyDictionary<string, object?> Values, IReadOnlyList<string> Errors, IReadOnlyList<string> ActiveKeys)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Valida y normaliza los valores de los campos de usuario de una entidad contra sus definiciones activas.
/// Los módulos la llaman antes de guardar; así la regla vive en un solo lugar.
/// </summary>
public interface IUdfValidator
{
    Task<UdfValidationResult> ValidateAsync(DbConnection connection, string entity,
        IReadOnlyDictionary<string, JsonElement>? input, CancellationToken ct = default);
}
