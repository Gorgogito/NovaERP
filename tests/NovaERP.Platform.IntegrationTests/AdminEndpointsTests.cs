using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class AdminEndpointsTests : IAsyncLifetime
{
    private const string TestKey = "clave-de-prueba-no-es-un-secreto";
    private readonly string _controlDb = "novaerp_api_" + Guid.NewGuid().ToString("N")[..10];
    private string _adminConn = "";
    private readonly List<string> _dbs = [];

    public async Task InitializeAsync()
    {
        if (RequiresPostgresFactAttribute.ConnectionString is not { } cs) return;
        _adminConn = cs;
        await Exec($"create database \"{_controlDb}\"");
    }

    public async Task DisposeAsync()
    {
        if (_adminConn == "") return;
        NpgsqlConnection.ClearAllPools();
        foreach (var db in _dbs.Append(_controlDb)) await Exec($"drop database if exists \"{db}\" with (force)");
    }

    private async Task Exec(string sql)
    {
        await using var c = new NpgsqlConnection(_adminConn);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }

    private WebApplicationFactory<Program> Factory(string? adminKey) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Default", new NpgsqlConnectionStringBuilder(_adminConn) { Database = _controlDb }.ConnectionString);
            b.UseSetting("Provisioning:AdminKey", adminKey ?? "");
        });

    [RequiresPostgresFact]
    public async Task Sin_clave_configurada_la_administracion_esta_deshabilitada()
    {
        using var f = Factory(null);
        var res = await f.CreateClient().GetAsync("/api/admin/tenants");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Clave_incorrecta_o_ausente_da_401()
    {
        using var f = Factory(TestKey);
        var c = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/admin/tenants")).StatusCode);
        c.DefaultRequestHeaders.Add("X-Admin-Key", "otra");
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/admin/tenants")).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Crea_y_lista_clientes_con_clave_correcta()
    {
        using var f = Factory(TestKey);
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("X-Admin-Key", TestKey);

        var created = await c.PostAsJsonAsync("/api/admin/tenants", new CreateTenantRequest("beta", "Beta SAC", "admin", "Clave-de-prueba-123"));
        _dbs.Add("novaerp_t_beta");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/api/admin/tenants", new CreateTenantRequest("beta", "Otra", "admin", "Clave-de-prueba-123"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/admin/tenants", new CreateTenantRequest("Bad-Slug", "X", "admin", "Clave-de-prueba-123"))).StatusCode);

        var list = await c.GetFromJsonAsync<TenantSummary[]>("/api/admin/tenants");
        var t = Assert.Single(list!);
        Assert.Equal(("beta", "active"), (t.Slug, t.Status));
    }
}
