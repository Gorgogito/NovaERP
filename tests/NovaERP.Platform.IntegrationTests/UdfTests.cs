using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Platform.Udf;

namespace NovaERP.Platform.IntegrationTests;

public class UdfValidatorUnitTests
{
    private static UdfDefinitionDto D(string key, string type, bool required = false, string[]? options = null)
        => new(Guid.NewGuid(), "bp.partner", key, key.ToUpper(), type, required, options, false, true, 0);

    private static Dictionary<string, JsonElement> In(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    [Fact]
    public void Valida_y_normaliza_cada_tipo()
    {
        var defs = new[] { D("nombre", "text"), D("monto", "number"), D("alta", "date"), D("vip", "boolean"), D("zona", "list", options: ["norte", "sur"]) };
        var r = UdfValidator.Validate(defs, In("""{"nombre":"  Ana ","monto":"12.50","alta":"2026-12-09","vip":true,"zona":"sur"}"""));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal("Ana", r.Values["nombre"]);
        Assert.Equal(12.50m, r.Values["monto"]);
        Assert.Equal("2026-12-09", r.Values["alta"]);
        Assert.Equal(true, r.Values["vip"]);
    }

    [Theory]
    [InlineData("""{"monto":"abc"}""")]
    [InlineData("""{"monto":true}""")]
    [InlineData("""{"alta":"09/12/2026"}""")]
    [InlineData("""{"alta":"2026-02-30"}""")]
    [InlineData("""{"vip":"si"}""")]
    [InlineData("""{"zona":"este"}""")]
    [InlineData("""{"nombre":5}""")]
    [InlineData("""{"desconocido":"x"}""")]
    public void Rechaza_valores_invalidos(string json)
    {
        var defs = new[] { D("nombre", "text"), D("monto", "number"), D("alta", "date"), D("vip", "boolean"), D("zona", "list", options: ["norte", "sur"]) };
        Assert.False(UdfValidator.Validate(defs, In(json)).IsValid);
    }

    [Fact]
    public void Obligatorios_vacios_o_nulos_fallan_y_opcionales_se_omiten()
    {
        var defs = new[] { D("req", "text", required: true), D("opc", "text") };
        Assert.False(UdfValidator.Validate(defs, In("""{"req":""}""")).IsValid);
        Assert.False(UdfValidator.Validate(defs, In("""{"req":null}""")).IsValid);
        Assert.False(UdfValidator.Validate(defs, null).IsValid);
        var ok = UdfValidator.Validate(defs, In("""{"req":"x","opc":""}"""));
        Assert.True(ok.IsValid);
        Assert.False(ok.Values.ContainsKey("opc"));
    }

    [Fact]
    public void Las_claves_no_distinguen_mayusculas_y_el_texto_largo_se_rechaza()
    {
        var defs = new[] { D("nombre", "text") };
        Assert.Equal("x", UdfValidator.Validate(defs, In("""{"NOMBRE":"x"}""")).Values["nombre"]);
        Assert.False(UdfValidator.Validate(defs, In($$"""{"nombre":"{{new string('a', 501)}}"}""")).IsValid);
    }
}

public class UdfApiTests() : TenantApiTestBase("udf")
{
    private static CreateUdfRequest Def(string key = "categoria", string type = "list", string[]? options = null) =>
        new("bp.partner", key, "Categoría", type, false, type == "list" ? options ?? ["A", "B"] : null, true, 0);

    [RequiresPostgresFact]
    public async Task Crea_lista_y_actualiza_sin_poder_cambiar_clave_ni_tipo()
    {
        var created = await Admin.PostAsJsonAsync("/api/udf", Def());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var d = (await created.Content.ReadFromJsonAsync<UdfDefinitionDto>())!;
        Assert.Equal(("categoria", "list"), (d.Key, d.DataType));

        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/udf", Def())).StatusCode);
        var upd = await Admin.PutAsJsonAsync($"/api/udf/{d.Id}", new UpdateUdfRequest("Categoría 2", true, ["A", "B", "C"], true, true, 5));
        var after = (await upd.Content.ReadFromJsonAsync<UdfDefinitionDto>())!;
        Assert.Equal(("categoria", "list", "Categoría 2", true), (after.Key, after.DataType, after.Label, after.Required));
        Assert.Equal(3, after.Options!.Count);
    }

    [RequiresPostgresFact]
    public async Task Valida_los_datos_de_la_definicion()
    {
        foreach (var bad in new[]
        {
            Def(key: "Mayus"), Def(key: "1abc"), Def(key: "a"), Def(type: "list", options: []), Def(type: "list", options: ["A", "A"]),
            Def(type: "decimal"), Def(key: "texto", type: "text") with { Options = ["x"] }, Def() with { Entity = "Mal Nombre" }, Def() with { Label = "" },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/udf", bad)).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task El_servicio_valida_contra_las_definiciones_activas_de_la_base()
    {
        await Admin.PostAsJsonAsync("/api/udf", Def(options: ["norte", "sur"]) with { Required = true });
        var d2 = await (await Admin.PostAsJsonAsync("/api/udf", new CreateUdfRequest("bp.partner", "credito", "Crédito", "number", false, null, false, 1))).Content.ReadFromJsonAsync<UdfDefinitionDto>();
        var validator = Factory.Services.GetRequiredService<IUdfValidator>();
        await using var conn = new NpgsqlConnection(TenantConn);
        await conn.OpenAsync();

        var good = await validator.ValidateAsync(conn, "bp.partner", JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"categoria":"sur","credito":1500.5}"""));
        Assert.True(good.IsValid, string.Join("; ", good.Errors));
        Assert.False((await validator.ValidateAsync(conn, "bp.partner", null)).IsValid);                // falta el obligatorio
        Assert.True((await validator.ValidateAsync(conn, "sales.invoice", null)).IsValid);              // otra entidad: sin campos

        // Un campo desactivado deja de aceptarse pero no es obligatorio
        await Admin.PutAsJsonAsync($"/api/udf/{d2!.Id}", new UpdateUdfRequest("Crédito", false, null, false, false, 1));
        var inactive = await validator.ValidateAsync(conn, "bp.partner", JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"categoria":"sur","credito":1}"""));
        Assert.False(inactive.IsValid);
    }

    [RequiresPostgresFact]
    public async Task Requiere_permisos_y_queda_auditado()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync("/api/udf")).StatusCode);
        await Admin.PostAsJsonAsync("/api/udf", Def());
        var audit = (await Admin.GetFromJsonAsync<AuditEntryDto[]>("/api/audit?action=udf"))!;
        Assert.Contains(audit, e => e.Action == "udf.create");
    }
}
