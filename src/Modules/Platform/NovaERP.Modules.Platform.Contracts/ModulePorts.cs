using Microsoft.AspNetCore.Http;
using Npgsql;

namespace NovaERP.Modules.Platform.Contracts;

/// <summary>Da acceso a la base del cliente indicado por el token (revalida que siga activo; si no, 401).</summary>
public interface ITenantDatabase
{
    Task<IResult> RunAsync(HttpContext ctx, Func<NpgsqlConnection, Task<IResult>> action);
}

/// <summary>Auditoría para otros módulos: se escribe dentro de la MISMA transacción del cambio.</summary>
public interface IAuditWriter
{
    Task WriteAsync(NpgsqlConnection c, NpgsqlTransaction tx, HttpContext ctx, string action, string? entity = null,
        string? entityId = null, object? detail = null, CancellationToken ct = default);
}

/// <summary>Datos del usuario autenticado, sin exponer detalles de las claims.</summary>
public static class CurrentUser
{
    public static Guid? Id(HttpContext ctx) => Guid.TryParse(ctx.User.FindFirst("sub")?.Value, out var g) ? g : null;
    public static string? Username(HttpContext ctx) => ctx.User.FindFirst("preferred_username")?.Value;
}
