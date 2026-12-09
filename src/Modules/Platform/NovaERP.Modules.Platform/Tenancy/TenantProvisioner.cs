using Microsoft.Extensions.Logging;
using Npgsql;
using NovaERP.BuildingBlocks.Persistence;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Platform.Identity;

namespace NovaERP.Modules.Platform.Tenancy;

internal enum ProvisionOutcome { Created, SlugInvalid, AlreadyExists, Failed }

/// <summary>
/// Crea la base de datos de un cliente, le aplica el esquema de Platform y lo deja activo.
/// Si algo falla después de crear la base, la elimina y marca el tenant como 'failed'.
/// </summary>
internal sealed class TenantProvisioner(TenantDirectory directory, PasswordService passwords, IEnumerable<TenantMigrationSet> migrationSets, ILogger<TenantProvisioner> log)
{
    /// <summary>Aplica los scripts de todos los módulos (Platform primero) a la base de un cliente.</summary>
    public async Task MigrateTenantAsync(string tenantConn, CancellationToken ct)
    {
        foreach (var set in migrationSets)
            await new MigrationRunner(set.Module, set.Assembly, set.ResourcePrefix).ApplyAsync(tenantConn, ct);
    }

    public async Task<(ProvisionOutcome Outcome, TenantInfo? Tenant)> ProvisionAsync(
        string rawSlug, string name, string adminUsername, string adminPassword, CancellationToken ct = default)
    {
        if (!TenantSlug.TryCreate(rawSlug, out var slug) || string.IsNullOrWhiteSpace(name) || name.Length > 200
            || string.IsNullOrWhiteSpace(adminUsername) || adminUsername.Trim().Length is < 3 or > 50
            || PasswordService.Validate(adminPassword, adminUsername) is not null)
            return (ProvisionOutcome.SlugInvalid, null);

        var id = Guid.NewGuid();
        if (!await directory.TryRegisterAsync(id, slug, name.Trim(), ct))
            return (ProvisionOutcome.AlreadyExists, null);

        var created = false;
        try
        {
            await CreateDatabaseAsync(slug, ct);
            created = true;
            var info = (await directory.FindAsync(slug.Value, ct))!;
            var tenantConn = directory.TenantConnectionString(info);
            await MigrateTenantAsync(tenantConn, ct);
            await SeedAsync(tenantConn, adminUsername.Trim(), adminPassword, ct);
            await directory.SetStatusAsync(id, TenantStatus.Active, ct);
            return (ProvisionOutcome.Created, info with { Status = TenantStatus.Active });
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Falló el aprovisionamiento del tenant {Slug}", slug.Value);
            if (created) await TryDropDatabaseAsync(slug, ct);
            await directory.SetStatusAsync(id, TenantStatus.Failed, CancellationToken.None);
            return (ProvisionOutcome.Failed, null);
        }
    }

    /// <summary>Rol de sistema 'admin' (todos los permisos) y el primer usuario administrador.</summary>
    private async Task SeedAsync(string tenantConn, string adminUser, string adminPassword, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(tenantConn);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var roleId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        await IdentityStore.InsertRoleAsync(conn, tx, roleId, "admin", "Administrador", system: true, admin: true, [], ct);
        await IdentityStore.InsertUserAsync(conn, tx, userId, adminUser, "Administrador", null, passwords.Hash(adminPassword), ct);
        await IdentityStore.SetUserRolesAsync(conn, tx, userId, ["admin"], ct);
        await tx.CommitAsync(ct);
    }

    // El nombre de la base viene de TenantSlug (solo [a-z0-9_]), por lo que es seguro entre comillas.
    private async Task CreateDatabaseAsync(TenantSlug slug, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(directory.ControlConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand($"create database \"{slug.DatabaseName}\" encoding 'UTF8'", conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task TryDropDatabaseAsync(TenantSlug slug, CancellationToken ct)
    {
        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var conn = new NpgsqlConnection(directory.ControlConnectionString);
            await conn.OpenAsync(CancellationToken.None);
            await using var cmd = new NpgsqlCommand($"drop database if exists \"{slug.DatabaseName}\" with (force)", conn);
            await cmd.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "No se pudo eliminar la base {Db} tras un aprovisionamiento fallido", slug.DatabaseName);
        }
    }
}
