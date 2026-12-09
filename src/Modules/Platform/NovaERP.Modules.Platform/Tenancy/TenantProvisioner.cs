using Microsoft.Extensions.Logging;
using Npgsql;
using NovaERP.BuildingBlocks.Persistence;

namespace NovaERP.Modules.Platform.Tenancy;

internal enum ProvisionOutcome { Created, SlugInvalid, AlreadyExists, Failed }

/// <summary>
/// Crea la base de datos de un cliente, le aplica el esquema de Platform y lo deja activo.
/// Si algo falla después de crear la base, la elimina y marca el tenant como 'failed'.
/// </summary>
internal sealed class TenantProvisioner(TenantDirectory directory, ILogger<TenantProvisioner> log)
{
    private static readonly MigrationRunner TenantMigrations =
        new("platform", typeof(TenantProvisioner).Assembly, "NovaERP.Modules.Platform.Migrations.Tenant");

    public async Task<(ProvisionOutcome Outcome, TenantInfo? Tenant)> ProvisionAsync(string rawSlug, string name, CancellationToken ct = default)
    {
        if (!TenantSlug.TryCreate(rawSlug, out var slug) || string.IsNullOrWhiteSpace(name) || name.Length > 200)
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
            await TenantMigrations.ApplyAsync(directory.TenantConnectionString(info), ct);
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
