using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class SettingsApiTests : IAsyncLifetime
{
    private const string AdminKey = "clave-operador-de-prueba";
    private const string SigningKey = "clave-de-firma-de-prueba-0123456789-abcdef";
    private const string AdminPw = "Clave-Segura-12345";
    private readonly string _controlDb = "novaerp_st_" + Guid.NewGuid().ToString("N")[..10];
    private string _adminConn = "";
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _admin = null!;

    public async Task InitializeAsync()
    {
        if (RequiresPostgresFactAttribute.ConnectionString is not { } cs) return;
        _adminConn = cs;
        await Exec($"create database \"{_controlDb}\"");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Default", new NpgsqlConnectionStringBuilder(cs) { Database = _controlDb }.ConnectionString);
            b.UseSetting("Provisioning:AdminKey", AdminKey);
            b.UseSetting("Jwt:SigningKey", SigningKey);
        });
        var http = _factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/admin/tenants") { Content = JsonContent.Create(new CreateTenantRequest("cfg", "Cfg", "admin", AdminPw)) };
        req.Headers.Add("X-Admin-Key", AdminKey);
        Assert.Equal(HttpStatusCode.Created, (await http.SendAsync(req)).StatusCode);
        var tok = (await (await http.PostAsJsonAsync("/api/auth/login", new LoginRequest("cfg", "admin", AdminPw))).Content.ReadFromJsonAsync<TokenResponse>())!;
        _admin = _factory.CreateClient();
        _admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok.AccessToken);
    }

    public async Task DisposeAsync()
    {
        if (_adminConn == "") return;
        _factory.Dispose();
        NpgsqlConnection.ClearAllPools();
        foreach (var db in new[] { "novaerp_t_cfg", _controlDb }) await Exec($"drop database if exists \"{db}\" with (force)");
    }

    private async Task Exec(string sql)
    {
        await using var c = new NpgsqlConnection(_adminConn);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }

    // ---------- monedas y tipos de cambio ----------
    [RequiresPostgresFact]
    public async Task Cliente_nuevo_trae_PEN_local_y_USD()
    {
        var cur = (await _admin.GetFromJsonAsync<CurrencyDto[]>("/api/currencies"))!;
        Assert.Equal("PEN", Assert.Single(cur, c => c.IsLocal).Code);
        Assert.Contains(cur, c => c.Code == "USD");
    }

    [RequiresPostgresFact]
    public async Task Moneda_valida_codigo_y_no_se_puede_desactivar_la_local()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PostAsJsonAsync("/api/currencies", new SaveCurrencyRequest("eur", "Euro", "€", 2, true))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _admin.PostAsJsonAsync("/api/currencies", new SaveCurrencyRequest("EUR", "Euro", "€", 2, true))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _admin.PostAsJsonAsync("/api/currencies", new SaveCurrencyRequest("EUR", "Euro", "€", 2, true))).StatusCode);
        var pen = await (await _admin.PutAsJsonAsync("/api/currencies/PEN", new SaveCurrencyRequest("PEN", "Sol", "S/", 2, false))).Content.ReadFromJsonAsync<CurrencyDto>();
        Assert.True(pen!.IsActive);   // la moneda local siempre queda activa
    }

    [RequiresPostgresFact]
    public async Task Tipo_de_cambio_se_busca_por_fecha_y_hereda_el_ultimo_vigente()
    {
        await _admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", new DateOnly(2026, 12, 1), 3.70m, 3.75m, "manual"));
        await _admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", new DateOnly(2026, 12, 4), 3.71m, 3.76m, null));

        var d1 = await _admin.GetFromJsonAsync<ExchangeRateDto>("/api/exchange-rates/lookup?currency=USD&date=2026-12-03");
        Assert.Equal((new DateOnly(2026, 12, 1), 3.75m), (d1!.RateDate, d1.Sell));            // fin de semana/feriado: el del día hábil anterior
        var d2 = await _admin.GetFromJsonAsync<ExchangeRateDto>("/api/exchange-rates/lookup?currency=USD&date=2026-12-09");
        Assert.Equal(new DateOnly(2026, 12, 4), d2!.RateDate);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.GetAsync("/api/exchange-rates/lookup?currency=USD&date=2026-11-30")).StatusCode);
        var pen = await _admin.GetFromJsonAsync<ExchangeRateDto>("/api/exchange-rates/lookup?currency=PEN&date=2026-12-09");
        Assert.Equal((1m, 1m), (pen!.Buy, pen.Sell));
    }

    [RequiresPostgresFact]
    public async Task Tipo_de_cambio_rechaza_valores_invalidos()
    {
        var d = new DateOnly(2026, 12, 1);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", d, 0m, 3.7m, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", d, 3.7m, -1m, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("PEN", d, 1m, 1m, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("XXX", d, 1m, 1m, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", new DateOnly(2099, 1, 1), 3.7m, 3.7m, null))).StatusCode);
    }

    // ---------- series ----------
    [RequiresPostgresFact]
    public async Task Serie_valida_y_no_permite_duplicados_ni_retroceder()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PostAsJsonAsync("/api/number-series", new CreateNumberSeriesRequest("Sales", "F001", 1, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PostAsJsonAsync("/api/number-series", new CreateNumberSeriesRequest("sales.invoice", "f001", 1, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PostAsJsonAsync("/api/number-series", new CreateNumberSeriesRequest("sales.invoice", "F001", 0, null))).StatusCode);
        var created = await _admin.PostAsJsonAsync("/api/number-series", new CreateNumberSeriesRequest("sales.invoice", "F001", 100, 8));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _admin.PostAsJsonAsync("/api/number-series", new CreateNumberSeriesRequest("sales.invoice", "F001", 1, null))).StatusCode);

        var s = (await created.Content.ReadFromJsonAsync<NumberSeriesDto>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await _admin.PutAsJsonAsync($"/api/number-series/{s.Id}", new UpdateNumberSeriesRequest(50, true))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _admin.PutAsJsonAsync($"/api/number-series/{s.Id}", new UpdateNumberSeriesRequest(200, true))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Numeracion_sin_saltos_ni_duplicados_bajo_concurrencia_y_con_rollback()
    {
        await _admin.PostAsJsonAsync("/api/number-series", new CreateNumberSeriesRequest("sales.invoice", "F777", 1, 8));
        var numbering = _factory.Services.GetRequiredService<INumberSeries>();
        var tenantConn = new NpgsqlConnectionStringBuilder(_adminConn) { Database = "novaerp_t_cfg" }.ConnectionString;

        async Task<IssuedNumber> Issue(bool commit)
        {
            await using var c = new NpgsqlConnection(tenantConn);
            await c.OpenAsync();
            await using var tx = await c.BeginTransactionAsync();
            var n = await numbering.NextAsync(c, tx, "sales.invoice", "F777");
            if (commit) await tx.CommitAsync(); else await tx.RollbackAsync();
            return n;
        }

        // 1) Un documento que se revierte NO consume número.
        var rolled = await Issue(commit: false);
        Assert.Equal(1, rolled.Number);
        var first = await Issue(commit: true);
        Assert.Equal((1, "F777-00000001"), (first.Number, first.Formatted));

        // 2) 20 emisores concurrentes obtienen 2..21, sin repetidos ni huecos.
        var all = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Issue(commit: true)));
        Assert.Equal(Enumerable.Range(2, 20).Select(i => (long)i), all.Select(n => n.Number).Order());

        // 3) Serie inexistente / tipo equivocado.
        await using var c = new NpgsqlConnection(tenantConn);
        await c.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => numbering.NextAsync(c, tx, "sales.invoice", "NOEXISTE"));
    }

    // ---------- parámetros con vigencia ----------
    [RequiresPostgresFact]
    public async Task Parametro_exige_fuente_y_es_inmutable()
    {
        var ok = new SaveParameterRequest("test.valor", new DateOnly(2026, 1, 1), "100", "Norma de prueba, art. 1");
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PostAsJsonAsync("/api/parameters", ok with { Source = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PostAsJsonAsync("/api/parameters", ok with { Key = "Mal Nombre" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _admin.PostAsJsonAsync("/api/parameters", ok)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _admin.PostAsJsonAsync("/api/parameters", ok with { Value = "999" })).StatusCode);

        // SQL directo tampoco puede modificar ni borrar
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_adminConn) { Database = "novaerp_t_cfg" }.ConnectionString);
        await conn.OpenAsync();
        foreach (var sql in new[] { "update platform.parameters set value = '1'", "delete from platform.parameters" })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        }
    }

    [RequiresPostgresFact]
    public async Task Parametro_se_resuelve_por_fecha_de_vigencia()
    {
        await _admin.PostAsJsonAsync("/api/parameters", new SaveParameterRequest("test.tasa", new DateOnly(2025, 1, 1), "10", "Fuente A"));
        await _admin.PostAsJsonAsync("/api/parameters", new SaveParameterRequest("test.tasa", new DateOnly(2026, 10, 1), "12", "Fuente B"));

        Assert.Equal("10", (await _admin.GetFromJsonAsync<ParameterDto>("/api/parameters/lookup?key=test.tasa&date=2026-09-30"))!.Value);
        Assert.Equal("12", (await _admin.GetFromJsonAsync<ParameterDto>("/api/parameters/lookup?key=test.tasa&date=2026-10-01"))!.Value);
        Assert.Equal("Fuente B", (await _admin.GetFromJsonAsync<ParameterDto>("/api/parameters/lookup?key=test.tasa&date=2026-12-09"))!.Source);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.GetAsync("/api/parameters/lookup?key=test.tasa&date=2024-12-31")).StatusCode);
        Assert.Equal(2, (await _admin.GetFromJsonAsync<ParameterDto[]>("/api/parameters?key=test.tasa"))!.Length);
    }

    [RequiresPostgresFact]
    public async Task Cambios_de_configuracion_quedan_auditados_y_exigen_permiso()
    {
        await _admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", new DateOnly(2026, 12, 2), 3.7m, 3.8m, "manual"));
        var audit = (await _admin.GetFromJsonAsync<AuditEntryDto[]>("/api/audit?action=exchange_rate"))!;
        Assert.Contains(audit, e => e.Action == "exchange_rate.save" && e.Username == "admin");

        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync("/api/currencies")).StatusCode);
    }
}
