using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NovaERP.Modules.Platform.Identity;
using NovaERP.Modules.Platform.Tenancy;

namespace NovaERP.Platform.IntegrationTests;

public class TenantProvisioningTests : IAsyncLifetime
{
    // Base de control desechable por ejecución: así las pruebas no dependen de estado previo.
    private readonly string _controlDb = "novaerp_ctl_" + Guid.NewGuid().ToString("N")[..10];
    private string _adminConn = null!;
    private string _controlConn = null!;
    private readonly List<string> _tenantDbs = [];
    private const string Pw = "Clave-de-prueba-123";

    public async Task InitializeAsync()
    {
        if (RequiresPostgresFactAttribute.ConnectionString is not { } cs) return;
        _adminConn = cs;
        _controlConn = new NpgsqlConnectionStringBuilder(cs) { Database = _controlDb }.ConnectionString;
        await ExecAdmin($"create database \"{_controlDb}\"");
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrEmpty(_adminConn)) return;
        NpgsqlConnection.ClearAllPools();
        foreach (var db in _tenantDbs.Append(_controlDb))
            await ExecAdmin($"drop database if exists \"{db}\" with (force)");
    }

    private async Task ExecAdmin(string sql)
    {
        await using var c = new NpgsqlConnection(_adminConn);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<(TenantDirectory Dir, TenantProvisioner Prov)> NewAsync()
    {
        var dir = new TenantDirectory(_controlConn);
        await dir.MigrateAsync();
        return (dir, new TenantProvisioner(dir, new PasswordService(), [new NovaERP.BuildingBlocks.TenantMigrationSet("platform", typeof(NovaERP.Modules.Platform.PlatformModule).Assembly, "NovaERP.Modules.Platform.Migrations.Tenant")], NullLogger<TenantProvisioner>.Instance));
    }

    [RequiresPostgresFact]
    public async Task Aprovisiona_una_base_independiente_con_el_esquema_de_Platform()
    {
        var (dir, prov) = await NewAsync();
        var (outcome, tenant) = await prov.ProvisionAsync("acme", "ACME S.A.C.", "admin", Pw);
        Assert.Equal(ProvisionOutcome.Created, outcome);
        _tenantDbs.Add(tenant!.DatabaseName);

        Assert.Equal("novaerp_t_acme", tenant.DatabaseName);
        Assert.Equal(TenantStatus.Active, (await dir.FindAsync("acme"))!.Status);

        // La base del tenant existe y tiene el esquema de Platform, separada de la de control.
        await using var conn = new NpgsqlConnection(dir.TenantConnectionString(tenant));
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "select (select count(*) from platform.tenant_settings), (select count(*) from information_schema.schemata where schema_name = 'control')", conn);
        await using var r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        Assert.Equal(1L, r.GetInt64(0));
        Assert.Equal(0L, r.GetInt64(1)); // el directorio de clientes NO está dentro de la base del cliente
    }

    [RequiresPostgresFact]
    public async Task Crea_el_rol_admin_y_el_primer_usuario()
    {
        var (dir, prov) = await NewAsync();
        var tenant = (await prov.ProvisionAsync("gamma", "Gamma", "jefe", Pw)).Tenant!;
        _tenantDbs.Add(tenant.DatabaseName);
        await using var conn = new NpgsqlConnection(dir.TenantConnectionString(tenant));
        await conn.OpenAsync();
        var user = await IdentityStore.FindUserByNameAsync(conn, "JEFE", default); // sin distinguir mayúsculas
        Assert.NotNull(user);
        Assert.NotEqual(Pw, user!.PasswordHash);                                   // nunca en claro
        Assert.True(new PasswordService().Verify(user.PasswordHash, Pw));
        Assert.Equal(NovaERP.Modules.Platform.Contracts.PlatformPermissions.All.Count, (await IdentityStore.PermissionsOfAsync(conn, user.Id, NovaERP.Modules.Platform.Contracts.PlatformPermissions.All, default)).Count);
    }

    [RequiresPostgresFact]
    public async Task Rechaza_administrador_con_contrasena_debil_sin_crear_nada()
    {
        var (dir, prov) = await NewAsync();
        Assert.Equal(ProvisionOutcome.SlugInvalid, (await prov.ProvisionAsync("delta", "D", "admin", "corta")).Outcome);
        Assert.Empty(await dir.ListAsync());
    }

    [RequiresPostgresFact]
    public async Task Dos_tenants_quedan_en_bases_distintas()
    {
        var (_, prov) = await NewAsync();
        var a = (await prov.ProvisionAsync("cliente_a", "A", "admin", Pw)).Tenant!;
        var b = (await prov.ProvisionAsync("cliente_b", "B", "admin", Pw)).Tenant!;
        _tenantDbs.AddRange([a.DatabaseName, b.DatabaseName]);
        Assert.NotEqual(a.DatabaseName, b.DatabaseName);
    }

    [RequiresPostgresFact]
    public async Task Rechaza_slug_duplicado()
    {
        var (_, prov) = await NewAsync();
        var first = await prov.ProvisionAsync("dup", "Uno", "admin", Pw);
        _tenantDbs.Add(first.Tenant!.DatabaseName);
        var (outcome, _) = await prov.ProvisionAsync("dup", "Dos", "admin", Pw);
        Assert.Equal(ProvisionOutcome.AlreadyExists, outcome);
    }

    [RequiresPostgresFact]
    public async Task Rechaza_slugs_peligrosos_sin_tocar_la_base()
    {
        var (dir, prov) = await NewAsync();
        foreach (var bad in new[] { "", "ab", "1abc", "Acme", "a-b-c", "a b c", "acme\"; drop database x; --", "postgres", "control", new string('a', 31) })
            Assert.Equal(ProvisionOutcome.SlugInvalid, (await prov.ProvisionAsync(bad, "X", "admin", Pw)).Outcome);
        Assert.Empty(await dir.ListAsync());
    }

    [RequiresPostgresFact]
    public async Task Migraciones_son_idempotentes_y_detectan_scripts_modificados()
    {
        var (dir, _) = await NewAsync();
        Assert.Empty(await dir.MigrateAsync()); // segunda vez: nada nuevo

        // Alterar el checksum registrado simula un script ya aplicado que fue editado.
        await using (var c = new NpgsqlConnection(_controlConn))
        {
            await c.OpenAsync();
            await using var cmd = new NpgsqlCommand("update public.__migrations set checksum = 'x' where module = 'platform-control'", c);
            await cmd.ExecuteNonQueryAsync();
        }
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => dir.MigrateAsync());
        Assert.Contains("fue modificado", ex.Message);
    }

    [Theory]
    [InlineData("acme", true)]
    [InlineData("a_b_9", true)]
    [InlineData("Acme", false)]
    [InlineData("1abc", false)]
    [InlineData("ab", false)]
    [InlineData("template1", false)]
    public void TenantSlug_valida(string slug, bool esperado)
        => Assert.Equal(esperado, TenantSlug.TryCreate(slug, out _));
}
