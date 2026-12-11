using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class PeruDocumentsTests
{
    // Ejemplos tomados de la documentación de python-stdnum (20512333797, 10054148289) y empresas conocidas.
    [Theory]
    [InlineData("20512333797")] [InlineData("10054148289")] [InlineData("20100070970")] [InlineData("20100047218")]
    public void Ruc_valido(string ruc) => Assert.True(PeruDocuments.IsValidRuc(ruc));

    [Theory]
    [InlineData("20512333798")]   // dígito verificador incorrecto
    [InlineData("12345678901")]   // prefijo desconocido
    [InlineData("2051233379")]    // corto
    [InlineData("205123337970")]  // largo
    [InlineData("2051233379A")] [InlineData("")] [InlineData(null)]
    public void Ruc_invalido(string? ruc) => Assert.False(PeruDocuments.IsValidRuc(ruc));

    [Fact] public void Dni_son_8_digitos()
    {
        Assert.True(PeruDocuments.IsValidDni("45678912"));
        foreach (var bad in new[] { "4567891", "456789123", "4567891A", "" }) Assert.False(PeruDocuments.IsValidDni(bad));
    }

    [Theory]
    [InlineData("6", "20512333797", true)] [InlineData("6", "20512333798", false)] [InlineData("1", "45678912", true)] [InlineData("1", "123", false)]
    [InlineData("0", null, true)] [InlineData("0", "123", false)] [InlineData("7", "AB12345", true)] [InlineData("7", "A-1", false)] [InlineData("9", "123", false)]
    public void Validate_por_tipo(string type, string? number, bool ok) => Assert.Equal(ok, PeruDocuments.Validate(type, number) is null);
}

public class MasterDataApiTests() : TenantApiTestBase("mdata")
{
    private static SavePartnerRequest Partner(string doc = "20512333797", string name = "Empresa SAC", Dictionary<string, JsonElement>? udf = null) =>
        new(true, false, DocTypes.Ruc, doc, name, null, "ventas@empresa.pe", null, "Av. Perú 123", 30, 5000m, "PEN", true, udf);

    private static SaveItemRequest Item(string code = "ART-001") =>
        new(code, "Laptop", ItemKinds.Inventory, "NIU", true, true, TaxAffectations.Taxed, 2500m, "PEN", true, null);

    [RequiresPostgresFact]
    public async Task Socio_se_crea_con_codigo_automatico_y_documento_validado()
    {
        var res = await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner());
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var p = (await res.Content.ReadFromJsonAsync<PartnerDto>())!;
        Assert.Equal("SN-00000001", p.Code);
        Assert.Equal((30, 5000m), (p.PaymentTermsDays, p.CreditLimit));
        Assert.Equal("SN-00000002", (await (await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner("20100070970", "Otra SAC"))).Content.ReadFromJsonAsync<PartnerDto>())!.Code);

        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner("20512333798"))).StatusCode);   // RUC con verificador malo
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner())).StatusCode);                 // documento duplicado
        // el rechazo no consume código
        Assert.Equal("SN-00000003", (await (await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner("20100047218", "Banco SA"))).Content.ReadFromJsonAsync<PartnerDto>())!.Code);
    }

    [RequiresPostgresFact]
    public async Task Validaciones_de_socio()
    {
        async Task<HttpStatusCode> Try(SavePartnerRequest r) => (await Admin.PostAsJsonAsync("/api/masterdata/partners", r)).StatusCode;
        var ok = Partner();
        Assert.Equal(HttpStatusCode.BadRequest, await Try(ok with { IsCustomer = false, IsSupplier = false }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(ok with { LegalName = " " }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(ok with { Email = "no-es-correo" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(ok with { CreditLimit = -1 }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(ok with { PaymentTermsDays = 400 }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(ok with { CurrencyCode = "pen" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(ok with { DocType = "9" }));
        // sin documento: permitido, y varios pueden coexistir
        var anon = ok with { DocType = DocTypes.None, DocNumber = null };
        Assert.Equal(HttpStatusCode.Created, await Try(anon with { LegalName = "Clientes varios" }));
        Assert.Equal(HttpStatusCode.Created, await Try(anon with { LegalName = "Otro sin documento" }));
        // DNI de persona natural
        Assert.Equal(HttpStatusCode.Created, await Try(ok with { DocType = DocTypes.Dni, DocNumber = "45678912", LegalName = "Ana Pérez" }));
    }

    [RequiresPostgresFact]
    public async Task Actualiza_busca_y_pagina_socios()
    {
        var p = (await (await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner())).Content.ReadFromJsonAsync<PartnerDto>())!;
        await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner("20100070970", "Proveedor Uno") with { IsCustomer = false, IsSupplier = true });
        await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner("20100047218", "Proveedor Dos") with { IsCustomer = true, IsSupplier = true });

        var upd = await Admin.PutAsJsonAsync($"/api/masterdata/partners/{p.Id}", Partner(name: "Empresa SAC (nuevo nombre)") with { IsActive = false, CreditLimit = 100m });
        var after = (await upd.Content.ReadFromJsonAsync<PartnerDto>())!;
        Assert.Equal(("Empresa SAC (nuevo nombre)", false, 100m, "SN-00000001"), (after.LegalName, after.IsActive, after.CreditLimit, after.Code));
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.PutAsJsonAsync($"/api/masterdata/partners/{Guid.NewGuid()}", Partner())).StatusCode);

        Assert.Equal(3, (await Admin.GetFromJsonAsync<PartnerSummary[]>("/api/masterdata/partners"))!.Length);
        Assert.Equal(2, (await Admin.GetFromJsonAsync<PartnerSummary[]>("/api/masterdata/partners?role=supplier"))!.Length);
        Assert.Equal("Proveedor Uno", (await Admin.GetFromJsonAsync<PartnerSummary[]>("/api/masterdata/partners?q=uno"))!.Single().LegalName);
        Assert.Single((await Admin.GetFromJsonAsync<PartnerSummary[]>("/api/masterdata/partners?q=20100070"))!);
        Assert.Empty((await Admin.GetFromJsonAsync<PartnerSummary[]>("/api/masterdata/partners?q=%25"))!);   // % no actúa como comodín
        var page1 = (await Admin.GetFromJsonAsync<PartnerSummary[]>("/api/masterdata/partners?take=2"))!;
        var page2 = (await Admin.GetFromJsonAsync<PartnerSummary[]>($"/api/masterdata/partners?take=2&after={page1[^1].Code}"))!;
        Assert.Equal(["SN-00000001", "SN-00000002", "SN-00000003"], page1.Concat(page2).Select(x => x.Code));
    }

    [RequiresPostgresFact]
    public async Task Contactos_se_agregan_y_quitan()
    {
        var raw = await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner());
        Assert.True(raw.StatusCode == HttpStatusCode.Created, await raw.Content.ReadAsStringAsync());
        var p = (await raw.Content.ReadFromJsonAsync<PartnerDto>())!;
        var res = await Admin.PostAsJsonAsync($"/api/masterdata/partners/{p.Id}/contacts", new SaveContactRequest("Luis Gómez", "Compras", "luis@empresa.pe", "999111222"));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var contact = (await res.Content.ReadFromJsonAsync<PartnerDto>())!.Contacts.Single();
        Assert.Equal("Luis Gómez", contact.Name);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync($"/api/masterdata/partners/{p.Id}/contacts", new SaveContactRequest("X", null, "mal", null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.PostAsJsonAsync($"/api/masterdata/partners/{Guid.NewGuid()}/contacts", new SaveContactRequest("X", null, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Admin.DeleteAsync($"/api/masterdata/partners/{p.Id}/contacts/{contact.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.DeleteAsync($"/api/masterdata/partners/{p.Id}/contacts/{contact.Id}")).StatusCode);
        Assert.Empty((await Admin.GetFromJsonAsync<PartnerDto>($"/api/masterdata/partners/{p.Id}"))!.Contacts);
    }

    [RequiresPostgresFact]
    public async Task Los_selectores_filtran_activos_y_uso_antes_de_recortar()
    {
        await Admin.PostAsJsonAsync("/api/masterdata/items", Item("A-1") with { IsActive = false });
        await Admin.PostAsJsonAsync("/api/masterdata/items", Item("A-2") with { IsSold = false });
        await Admin.PostAsJsonAsync("/api/masterdata/items", Item("A-3") with { IsPurchased = false });
        async Task<string[]> Codes(string query) => [.. (await Admin.GetFromJsonAsync<ItemDto[]>($"/api/masterdata/items?{query}"))!.Select(i => i.Code)];
        Assert.Equal(["A-3"], await Codes("active=true&use=sale&take=1"));
        Assert.Equal(["A-2"], await Codes("active=true&use=purchase&take=1"));
        Assert.Equal(3, (await Codes("")).Length);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.GetAsync("/api/masterdata/items?use=otro")).StatusCode);

        await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner() with { IsActive = false });
        await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner("20100070970", "Activa SAC"));
        Assert.Equal("Activa SAC", (await Admin.GetFromJsonAsync<PartnerSummary[]>("/api/masterdata/partners?role=customer&active=true&take=1"))!.Single().LegalName);
    }

    [RequiresPostgresFact]
    public async Task Editar_conserva_los_valores_de_campos_desactivados()
    {
        await Admin.PostAsJsonAsync("/api/udf", new CreateUdfRequest("md.partner", "zona", "Zona", "text", false, null, false, 0));
        var old = (await (await Admin.PostAsJsonAsync("/api/udf", new CreateUdfRequest("md.partner", "antiguo", "Antiguo", "text", false, null, false, 1))).Content.ReadFromJsonAsync<UdfDefinitionDto>())!;
        Dictionary<string, JsonElement> U(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        var p = (await (await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner(udf: U("""{"zona":"norte","antiguo":"A-7"}""")))).Content.ReadFromJsonAsync<PartnerDto>())!;
        await Admin.PutAsJsonAsync($"/api/udf/{old.Id}", new UpdateUdfRequest("Antiguo", false, null, false, false, 1));
        Assert.Equal(["zona"], (await Admin.GetFromJsonAsync<UdfDefinitionDto[]>("/api/udf/active/md.partner"))!.Select(d => d.Key));

        var res = await Admin.PutAsJsonAsync($"/api/masterdata/partners/{p.Id}", Partner());   // se vacía el campo activo
        var saved = (await res.Content.ReadFromJsonAsync<PartnerDto>())!;
        Assert.False(saved.Udf.TryGetProperty("zona", out _));
        Assert.Equal("A-7", saved.Udf.GetProperty("antiguo").GetString());
    }

    [RequiresPostgresFact]
    public async Task Campos_de_usuario_se_validan_y_se_guardan_en_el_socio()
    {
        await Admin.PostAsJsonAsync("/api/udf", new CreateUdfRequest("md.partner", "segmento", "Segmento", "list", true, ["A", "B"], true, 0));
        await Admin.PostAsJsonAsync("/api/udf", new CreateUdfRequest("md.partner", "aniversario", "Aniversario", "date", false, null, false, 1));
        static Dictionary<string, JsonElement> U(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner())).StatusCode);                              // falta el obligatorio
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner(udf: U("""{"segmento":"Z"}""")))).StatusCode);  // opción inexistente
        var res = await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner(udf: U("""{"segmento":"A","aniversario":"2020-05-17"}""")));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var p = (await res.Content.ReadFromJsonAsync<PartnerDto>())!;
        Assert.Equal("A", p.Udf.GetProperty("segmento").GetString());
        Assert.Equal("2020-05-17", p.Udf.GetProperty("aniversario").GetString());
    }

    [RequiresPostgresFact]
    public async Task Articulos_unidades_y_reglas()
    {
        var uoms = (await Admin.GetFromJsonAsync<UomDto[]>("/api/masterdata/uoms"))!;
        Assert.Contains(uoms, u => u.Code == "NIU");
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync("/api/masterdata/uoms", new SaveUomRequest("DZN", "Docena"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/masterdata/uoms", new SaveUomRequest("DZN", "Docena"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/masterdata/uoms", new SaveUomRequest("dzn", "x"))).StatusCode);

        var res = await Admin.PostAsJsonAsync("/api/masterdata/items", Item());
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var item = (await res.Content.ReadFromJsonAsync<ItemDto>())!;
        Assert.Equal((2500m, "NIU"), (item.ListPrice, item.UomCode));
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/masterdata/items", Item())).StatusCode);

        async Task<HttpStatusCode> Try(SaveItemRequest r) => (await Admin.PostAsJsonAsync("/api/masterdata/items", r)).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Item("art 2")));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Item("ART-2") with { Kind = "otro" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Item("ART-3") with { TaxAffectation = "x" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Item("ART-4") with { ListPrice = -1m }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Item("ART-5") with { IsSold = false, IsPurchased = false }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Item("ART-6") with { UomCode = "ZZZ" }));   // unidad inexistente

        var upd = await Admin.PutAsJsonAsync($"/api/masterdata/items/{item.Id}", Item() with { Name = "Laptop 15", ListPrice = 2400m });
        Assert.Equal("Laptop 15", (await upd.Content.ReadFromJsonAsync<ItemDto>())!.Name);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PutAsJsonAsync($"/api/masterdata/items/{item.Id}", Item("OTRO"))).StatusCode);   // el código no cambia
        Assert.Single((await Admin.GetFromJsonAsync<ItemDto[]>("/api/masterdata/items?q=laptop"))!);
        Assert.Empty((await Admin.GetFromJsonAsync<ItemDto[]>("/api/masterdata/items?kind=service"))!);
    }

    [RequiresPostgresFact]
    public async Task Permisos_y_auditoria()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync("/api/masterdata/partners")).StatusCode);
        await Admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("lector", "Lector", [MasterDataPermissions.PartnersRead]));
        await Admin.PostAsJsonAsync("/api/users", new CreateUserRequest("lectora", "Lectora", null, "Clave-Segura-67890", ["lector"]));
        var tok = (await (await Factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("mdata", "lectora", "Clave-Segura-67890"))).Content.ReadFromJsonAsync<TokenResponse>())!;
        var reader = Factory.CreateClient();
        reader.DefaultRequestHeaders.Authorization = new("Bearer", tok.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/masterdata/partners")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/masterdata/partners", Partner())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/masterdata/items")).StatusCode);

        var p = (await (await Admin.PostAsJsonAsync("/api/masterdata/partners", Partner())).Content.ReadFromJsonAsync<PartnerDto>())!;
        var audit = (await Admin.GetFromJsonAsync<AuditEntryDto[]>("/api/audit?action=partner"))!;
        Assert.Contains(audit, a => a.Action == "partner.create" && a.EntityId == p.Id.ToString());
    }
}
