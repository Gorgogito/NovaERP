using System.Data.Common;

namespace NovaERP.Modules.Platform.Contracts;

/// <summary>Consulta de usuarios y roles para otros módulos (p. ej. aprobaciones), sin exponer las tablas.</summary>
public interface IUserDirectory
{
    /// <summary>Códigos de los roles del usuario (en minúscula).</summary>
    Task<IReadOnlyList<string>> RoleCodesOfAsync(DbConnection connection, Guid userId, CancellationToken ct = default);
    Task<IReadOnlySet<Guid>> ActiveUsersAsync(DbConnection connection, IEnumerable<Guid> ids, CancellationToken ct = default);
    Task<IReadOnlySet<string>> ExistingRolesAsync(DbConnection connection, IEnumerable<string> codes, CancellationToken ct = default);
}

public sealed record ParameterValue(string Key, DateOnly ValidFrom, string Value, string Source);

/// <summary>Lectura de parámetros con vigencia (tasas, cuentas contables…).</summary>
public interface IParameters
{
    /// <summary>Valor vigente a la fecha, o null si no hay ninguno.</summary>
    Task<ParameterValue?> GetAsync(DbConnection connection, string key, DateOnly date, CancellationToken ct = default);
    /// <summary>Registra una vigencia nueva (dentro de la transacción dada). false si esa clave y fecha ya existen.</summary>
    Task<bool> AddAsync(DbConnection connection, DbTransaction transaction, string key, DateOnly validFrom, string value, string source, Guid? userId, CancellationToken ct = default);
}
