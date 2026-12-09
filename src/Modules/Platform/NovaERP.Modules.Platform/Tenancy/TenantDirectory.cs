using Npgsql;
using NovaERP.BuildingBlocks.Persistence;

namespace NovaERP.Modules.Platform.Tenancy;

/// <summary>Directorio de clientes (tenants), guardado en la base de control.</summary>
internal sealed class TenantDirectory(string controlConnectionString)
{
    private static readonly MigrationRunner Migrations =
        new("platform-control", typeof(TenantDirectory).Assembly, "NovaERP.Modules.Platform.Migrations.Control");

    public string ControlConnectionString => controlConnectionString;

    public Task<IReadOnlyList<string>> MigrateAsync(CancellationToken ct = default)
        => Migrations.ApplyAsync(controlConnectionString, ct);

    public async Task<TenantInfo?> FindAsync(string slug, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(controlConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "select id, slug, name, database_name, status, created_at from control.tenants where slug = @s", conn);
        cmd.Parameters.AddWithValue("s", slug);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Map(r) : null;
    }

    public async Task<IReadOnlyList<TenantInfo>> ListAsync(CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(controlConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "select id, slug, name, database_name, status, created_at from control.tenants order by slug", conn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<TenantInfo>();
        while (await r.ReadAsync(ct)) list.Add(Map(r));
        return list;
    }

    /// <summary>Registra el tenant en estado 'provisioning'. Devuelve false si el slug ya existe.</summary>
    public async Task<bool> TryRegisterAsync(Guid id, TenantSlug slug, string name, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(controlConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            insert into control.tenants(id, slug, name, database_name, status)
            values (@id, @slug, @name, @db, 'provisioning')
            on conflict (slug) do nothing
            """, conn);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("slug", slug.Value);
        cmd.Parameters.AddWithValue("name", name);
        cmd.Parameters.AddWithValue("db", slug.DatabaseName);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task SetStatusAsync(Guid id, TenantStatus status, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(controlConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("update control.tenants set status = @st where id = @id", conn);
        cmd.Parameters.AddWithValue("st", status.ToString().ToLowerInvariant());
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Cadena de conexión de la base del tenant: mismo servidor y credenciales, otra base.</summary>
    public string TenantConnectionString(TenantInfo tenant)
        => new NpgsqlConnectionStringBuilder(controlConnectionString) { Database = tenant.DatabaseName }.ConnectionString;

    private static TenantInfo Map(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3),
        Enum.Parse<TenantStatus>(r.GetString(4), ignoreCase: true), r.GetFieldValue<DateTimeOffset>(5));
}
