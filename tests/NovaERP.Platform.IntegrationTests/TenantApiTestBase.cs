using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Platform.IntegrationTests;

/// <summary>Base para pruebas de API: base de control desechable + un cliente aprovisionado + un HttpClient de administrador.</summary>
public abstract class TenantApiTestBase(string tenantSlug) : IAsyncLifetime
{
    protected const string AdminPw = "Clave-Segura-12345";
    private const string OperatorKey = "clave-operador-de-prueba";
    private const string SigningKey = "clave-de-firma-de-prueba-0123456789-abcdef";   // solo pruebas
    private readonly string _controlDb = "novaerp_tb_" + Guid.NewGuid().ToString("N")[..10];
    protected string ServerConn = "";
    protected WebApplicationFactory<Program> Factory = null!;
    protected HttpClient Admin = null!;
    /// <summary>Modo del OSE para el host de prueba: "emulator" (por defecto) o "none".</summary>
    protected virtual string OseMode => "emulator";
    protected string TenantDb => "novaerp_t_" + tenantSlug;
    protected string TenantConn => new NpgsqlConnectionStringBuilder(ServerConn) { Database = TenantDb }.ConnectionString;

    public async Task InitializeAsync()
    {
        if (RequiresPostgresFactAttribute.ConnectionString is not { } cs) return;
        ServerConn = cs;
        await Exec($"create database \"{_controlDb}\"");
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Default", new NpgsqlConnectionStringBuilder(cs) { Database = _controlDb }.ConnectionString);
            b.UseSetting("Provisioning:AdminKey", OperatorKey);
            b.UseSetting("Jwt:SigningKey", SigningKey);
            b.UseSetting("Ose:Mode", OseMode);
            b.UseSetting("Ose:EmulatorMaxAgeDays", "36500");      // las pruebas usan fechas fijas
        });
        var http = Factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/admin/tenants") { Content = JsonContent.Create(new CreateTenantRequest(tenantSlug, tenantSlug, "admin", AdminPw)) };
        req.Headers.Add("X-Admin-Key", OperatorKey);
        Assert.Equal(HttpStatusCode.Created, (await http.SendAsync(req)).StatusCode);
        var tok = (await (await http.PostAsJsonAsync("/api/auth/login", new LoginRequest(tenantSlug, "admin", AdminPw))).Content.ReadFromJsonAsync<TokenResponse>())!;
        Admin = Factory.CreateClient();
        Admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok.AccessToken);
    }

    public async Task DisposeAsync()
    {
        if (ServerConn == "") return;
        Factory.Dispose();
        NpgsqlConnection.ClearAllPools();
        foreach (var db in new[] { TenantDb, _controlDb }) await Exec($"drop database if exists \"{db}\" with (force)");
    }

    protected async Task Exec(string sql)
    {
        await using var c = new NpgsqlConnection(ServerConn);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }
}
