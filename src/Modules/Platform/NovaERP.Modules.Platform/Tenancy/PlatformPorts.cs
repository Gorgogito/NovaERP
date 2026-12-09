using Microsoft.AspNetCore.Http;
using Npgsql;
using NovaERP.Modules.Platform.Audit;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Platform.Identity;

namespace NovaERP.Modules.Platform.Tenancy;

internal sealed class TenantDatabase(TenantConnections tc) : ITenantDatabase
{
    public Task<IResult> RunAsync(HttpContext ctx, Func<NpgsqlConnection, Task<IResult>> action) => IdentityEndpoints.Db(ctx, tc, action);
}

internal sealed class AuditWriter : IAuditWriter
{
    public Task WriteAsync(NpgsqlConnection c, NpgsqlTransaction tx, HttpContext ctx, string action, string? entity = null,
        string? entityId = null, object? detail = null, CancellationToken ct = default)
        => AuditLog.WriteAsync(c, tx, Actor.From(ctx), action, entity, entityId, detail, ct);
}

/// <summary>Catálogo de permisos = los de Platform + los que declaren los demás módulos.</summary>
internal sealed class PermissionCatalog(IEnumerable<NovaERP.BuildingBlocks.ModulePermissions> contributions)
{
    public IReadOnlyList<string> All { get; } =
        PlatformPermissions.All.Concat(contributions.SelectMany(c => c.Permissions)).Distinct().Order().ToList();
}
