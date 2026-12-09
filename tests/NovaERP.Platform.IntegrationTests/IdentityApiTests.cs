using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Platform.IntegrationTests;

/// <summary>Flujo completo por HTTP: aprovisionar cliente, iniciar sesión, usuarios, roles, permisos, refresh y aislamiento.</summary>
public class IdentityApiTests : IAsyncLifetime
{
    private const string AdminKey = "clave-operador-de-prueba";
    private const string SigningKey = "clave-de-firma-de-prueba-0123456789-abcdef";   // >= 32 bytes; solo para pruebas
    private const string AdminPw = "Clave-Segura-12345";
    private readonly string _controlDb = "novaerp_id_" + Guid.NewGuid().ToString("N")[..10];
    private string _adminConn = "";
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _http = null!;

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
        _http = _factory.CreateClient();
        foreach (var t in new[] { "uno", "dos" })
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/admin/tenants") { Content = JsonContent.Create(new CreateTenantRequest(t, t.ToUpper(), "admin", AdminPw)) };
            req.Headers.Add("X-Admin-Key", AdminKey);
            Assert.Equal(HttpStatusCode.Created, (await _http.SendAsync(req)).StatusCode);
        }
    }

    public async Task DisposeAsync()
    {
        if (_adminConn == "") return;
        _factory.Dispose();
        NpgsqlConnection.ClearAllPools();
        foreach (var db in new[] { "novaerp_t_uno", "novaerp_t_dos", _controlDb }) await Exec($"drop database if exists \"{db}\" with (force)");
    }

    private async Task Exec(string sql)
    {
        await using var c = new NpgsqlConnection(_adminConn);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<TokenResponse> Login(string tenant, string user, string pw)
    {
        var res = await _http.PostAsJsonAsync("/api/auth/login", new LoginRequest(tenant, user, pw));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<TokenResponse>())!;
    }

    private HttpClient As(TokenResponse t)
    {
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", t.AccessToken);
        return c;
    }

    [RequiresPostgresFact]
    public async Task Login_correcto_devuelve_token_y_me_refleja_los_permisos()
    {
        var t = await Login("uno", "admin", AdminPw);
        var me = await As(t).GetFromJsonAsync<MeResponse>("/api/me");
        Assert.Equal(("uno", "admin"), (me!.Tenant, me.Username));
        var catalog = (await As(t).GetFromJsonAsync<string[]>("/api/permissions"))!;
        Assert.Equal(catalog.Order(), me.Permissions.Order());   // admin: todo el catálogo, de cualquier módulo
        Assert.Subset(catalog.ToHashSet(), PlatformPermissions.All.ToHashSet());
    }

    [RequiresPostgresFact]
    public async Task Cualquier_fallo_de_login_responde_igual()
    {
        foreach (var (tenant, user, pw) in new[] { ("uno", "admin", "mala-clave-123"), ("uno", "nadie", AdminPw), ("noexiste", "admin", AdminPw), ("Bad Slug", "admin", AdminPw), ("uno", "", "") })
        {
            var res = await _http.PostAsJsonAsync("/api/auth/login", new LoginRequest(tenant, user, pw));
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            Assert.Contains("Credenciales inválidas", await res.Content.ReadAsStringAsync());
        }
    }

    [RequiresPostgresFact]
    public async Task Cinco_fallos_bloquean_la_cuenta_aunque_luego_se_use_la_clave_correcta()
    {
        var created = await As(await Login("uno", "admin", AdminPw)).PostAsJsonAsync("/api/users",
            new CreateUserRequest("bloqueable", "Bloqueable", null, "Clave-Larga-12345", ["admin"]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsJsonAsync("/api/auth/login", new LoginRequest("uno", "bloqueable", "incorrecta-123456"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsJsonAsync("/api/auth/login", new LoginRequest("uno", "bloqueable", "Clave-Larga-12345"))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Endpoints_protegidos_exigen_token_y_permiso()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync("/api/users")).StatusCode);

        var admin = As(await Login("uno", "admin", AdminPw));
        // Rol de solo lectura de usuarios
        var role = await admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("lector", "Lector", [PlatformPermissions.UsersRead]));
        Assert.Equal(HttpStatusCode.Created, role.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("ana", "Ana", null, "Clave-Lectora-123456", ["lector"]))).StatusCode);

        var ana = As(await Login("uno", "ana", "Clave-Lectora-123456"));
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ana.PostAsJsonAsync("/api/users", new CreateUserRequest("x1234", "X", null, "Clave-X-1234567", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ana.GetAsync("/api/roles")).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Un_token_de_un_cliente_no_da_acceso_a_los_datos_de_otro()
    {
        var admin1 = As(await Login("uno", "admin", AdminPw));
        await admin1.PostAsJsonAsync("/api/users", new CreateUserRequest("solo_en_uno", "Solo", null, "Clave-Solo-12345", null));

        var admin2 = As(await Login("dos", "admin", AdminPw));
        var enDos = await admin2.GetFromJsonAsync<UserDto[]>("/api/users");
        Assert.DoesNotContain(enDos!, u => u.Username == "solo_en_uno");           // cada cliente ve solo su base
        var enUno = await admin1.GetFromJsonAsync<UserDto[]>("/api/users");
        Assert.Contains(enUno!, u => u.Username == "solo_en_uno");
        // El usuario de un cliente no puede iniciar sesión en el otro
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsJsonAsync("/api/auth/login", new LoginRequest("dos", "solo_en_uno", "Clave-Solo-12345"))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Refresh_rota_el_token_y_reusar_uno_viejo_revoca_la_sesion()
    {
        var t1 = await Login("uno", "admin", AdminPw);
        var r2 = await _http.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest("uno", t1.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        var t2 = (await r2.Content.ReadFromJsonAsync<TokenResponse>())!;
        Assert.NotEqual(t1.RefreshToken, t2.RefreshToken);

        // Reusar el token ya rotado: se rechaza y se invalidan también los nuevos.
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest("uno", t1.RefreshToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest("uno", t2.RefreshToken))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Desactivar_usuario_y_cambiar_clave_cierran_sus_sesiones()
    {
        var admin = As(await Login("uno", "admin", AdminPw));
        var created = await (await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("temporal", "Temporal", null, "Clave-Temp-123456", ["admin"]))).Content.ReadFromJsonAsync<UserDto>();
        var sesion = await Login("uno", "temporal", "Clave-Temp-123456");

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/users/{created!.Id}/password", new ResetPasswordRequest("Otra-Clave-654321"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest("uno", sesion.RefreshToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsJsonAsync("/api/auth/login", new LoginRequest("uno", "temporal", "Clave-Temp-123456"))).StatusCode);
        await Login("uno", "temporal", "Otra-Clave-654321");

        await admin.PutAsJsonAsync($"/api/users/{created.Id}", new UpdateUserRequest("Temporal", null, false, null));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsJsonAsync("/api/auth/login", new LoginRequest("uno", "temporal", "Otra-Clave-654321"))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task No_se_puede_dejar_el_sistema_sin_administrador_ni_tocar_roles_de_sistema()
    {
        var admin = As(await Login("uno", "admin", AdminPw));
        var users = await admin.GetFromJsonAsync<UserDto[]>("/api/users");
        var me = users!.Single(u => u.Username == "admin");

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/users/{me.Id}", new UpdateUserRequest("Administrador", null, false, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/users/{me.Id}", new UpdateUserRequest("Administrador", null, true, []))).StatusCode);

        var adminRole = (await admin.GetFromJsonAsync<RoleDto[]>("/api/roles"))!.Single(r => r.Code == "admin");
        Assert.True(adminRole.IsSystem);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/roles/{adminRole.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/roles/{adminRole.Id}", new SaveRoleRequest("admin", "X", []))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Valida_politica_de_contrasenas_y_duplicados()
    {
        var admin = As(await Login("uno", "admin", AdminPw));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("nuevo1", "N", null, "corta", null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("nuevo1", "N", null, "Clave-Larga-12345", ["rol_que_no_existe"]))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("nuevo1", "N", null, "Clave-Larga-12345", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("NUEVO1", "N", null, "Clave-Larga-12345", null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("r1", "R1", ["permiso.inventado"]))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Token_manipulado_o_de_otra_clave_es_rechazado()
    {
        var t = await Login("uno", "admin", AdminPw);
        var tampered = t.AccessToken[..^3] + (t.AccessToken[^3] == 'A' ? "BBB" : "AAA");
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tampered);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/me")).StatusCode);
    }

    // ---------- Auditoría ----------

    private async Task<AuditEntryDto[]> Audit(HttpClient c, string query = "")
        => (await c.GetFromJsonAsync<AuditEntryDto[]>("/api/audit" + query))!;

    [RequiresPostgresFact]
    public async Task Auditoria_registra_login_fallido_y_exitoso_sin_secretos()
    {
        await _http.PostAsJsonAsync("/api/auth/login", new LoginRequest("dos", "admin", "clave-equivocada-1"));
        var admin = As(await Login("dos", "admin", AdminPw));
        var all = await Audit(admin);
        Assert.Contains(all, e => e.Action == "auth.login_failed" && e.DetailJson!.Contains("bad_password"));
        Assert.Contains(all, e => e.Action == "auth.login" && e.Username == "admin");
        // Nunca aparecen contraseñas ni tokens en el registro
        Assert.DoesNotContain(all, e => (e.DetailJson ?? "").Contains(AdminPw) || (e.DetailJson ?? "").Contains("clave-equivocada-1"));
    }

    [RequiresPostgresFact]
    public async Task Auditoria_registra_cambios_con_actor_y_sin_contrasenas()
    {
        var admin = As(await Login("uno", "admin", AdminPw));
        var created = await (await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("auditado", "Auditado", null, "Clave-Auditada-12345", null))).Content.ReadFromJsonAsync<UserDto>();
        await admin.PostAsJsonAsync($"/api/users/{created!.Id}/password", new ResetPasswordRequest("Nueva-Clave-Auditada-9"));

        var entries = await Audit(admin, $"?entity=user&entityId={created.Id}");
        var creation = Assert.Single(entries, e => e.Action == "user.create");
        Assert.Equal("admin", creation.Username);
        Assert.NotNull(creation.UserId);
        Assert.Contains(entries, e => e.Action == "user.password_reset");
        Assert.All(entries, e => { Assert.DoesNotContain("Clave-Auditada", e.DetailJson ?? ""); Assert.DoesNotContain("Nueva-Clave", e.DetailJson ?? ""); });
    }

    [RequiresPostgresFact]
    public async Task Auditoria_requiere_permiso_y_pagina_por_cursor()
    {
        var admin = As(await Login("uno", "admin", AdminPw));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync("/api/audit")).StatusCode);

        await admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("sin_audit", "Sin auditoría", [PlatformPermissions.UsersRead]));
        await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("curioso", "Curioso", null, "Clave-Curiosa-12345", ["sin_audit"]));
        var curioso = As(await Login("uno", "curioso", "Clave-Curiosa-12345"));
        Assert.Equal(HttpStatusCode.Forbidden, (await curioso.GetAsync("/api/audit")).StatusCode);

        var page1 = await Audit(admin, "?take=2");
        Assert.Equal(2, page1.Length);
        var page2 = await Audit(admin, $"?take=2&before={page1[^1].Id}");
        Assert.All(page2, e => Assert.True(e.Id < page1[^1].Id));
        Assert.True(page1[0].Id > page1[1].Id);                       // más reciente primero
    }

    [RequiresPostgresFact]
    public async Task Auditoria_es_inmutable_incluso_con_SQL_directo()
    {
        var admin = As(await Login("dos", "admin", AdminPw));
        Assert.NotEmpty(await Audit(admin));

        var tenantConn = new NpgsqlConnectionStringBuilder(_adminConn) { Database = "novaerp_t_dos" }.ConnectionString;
        await using var conn = new NpgsqlConnection(tenantConn);
        await conn.OpenAsync();
        foreach (var sql in new[] { "update platform.audit_log set action = 'x'", "delete from platform.audit_log", "truncate platform.audit_log" })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Contains("solo añadir", ex.MessageText);
        }
    }
}
