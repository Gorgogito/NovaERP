using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.Crm.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class CrmApiTests() : TenantApiTestBase("crmt")
{
    private static SaveOpportunityRequest Opp(string title = "Venta de laptops", decimal amount = 10000m, Guid? partner = null, string? prospect = "Prospecto SAC") =>
        new(title, partner, partner is null ? prospect : null, "Luis", "luis@x.pe", null, amount, "PEN", new DateOnly(2027, 1, 31), null, "web", null);

    private async Task<OpportunityDto> Create(SaveOpportunityRequest r)
    {
        var res = await Admin.PostAsJsonAsync("/api/crm/opportunities", r);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<OpportunityDto>())!;
    }

    private async Task<OpportunityDto> Move(Guid id, string stage, string? reason = null)
    {
        var res = await Admin.PostAsJsonAsync($"/api/crm/opportunities/{id}/stage", new MoveStageRequest(stage, reason));
        Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<OpportunityDto>())!;
    }

    [RequiresPostgresFact]
    public async Task Crea_oportunidad_con_numero_etapa_inicial_y_propietario()
    {
        var o = await Create(Opp());
        Assert.Equal(("OP-00000001", "new", "open", "Prospecto SAC"), (o.Number, o.StageCode, o.Status, o.DisplayName));
        Assert.NotNull(o.OwnerUserId);                                   // por defecto, quien la creó
        Assert.Equal("new", Assert.Single(o.History).ToStage);
        Assert.Equal("OP-00000002", (await Create(Opp("Otra"))).Number);
        Assert.Equal(6, (await Admin.GetFromJsonAsync<StageDto[]>("/api/crm/stages"))!.Length);
    }

    [RequiresPostgresFact]
    public async Task Validaciones_de_alta()
    {
        async Task<HttpStatusCode> Try(SaveOpportunityRequest r) => (await Admin.PostAsJsonAsync("/api/crm/opportunities", r)).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Opp(title: " ")));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Opp(prospect: null)));            // sin socio ni prospecto
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Opp(amount: -1)));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Opp(amount: 1.005m)));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Opp() with { ContactEmail = "mal" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Opp() with { CurrencyCode = "pen" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Opp(partner: Guid.NewGuid())));   // socio inexistente
    }

    [RequiresPostgresFact]
    public async Task Con_socio_existente_toma_su_nombre_y_un_socio_inactivo_se_rechaza()
    {
        var p = (await (await Admin.PostAsJsonAsync("/api/masterdata/partners", new SavePartnerRequest(true, false, DocTypes.Ruc, "20512333797", "Cliente Real SAC",
            null, null, null, null, 0, 0m, "PEN", true, null))).Content.ReadFromJsonAsync<PartnerDto>())!;
        var o = await Create(Opp(partner: p.Id));
        Assert.Equal(("Cliente Real SAC", p.Id), (o.DisplayName, o.PartnerId));

        await Admin.PutAsJsonAsync($"/api/masterdata/partners/{p.Id}", new SavePartnerRequest(true, false, DocTypes.Ruc, "20512333797", "Cliente Real SAC", null, null, null, null, 0, 0m, "PEN", false, null));
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/crm/opportunities", Opp(partner: p.Id))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Embudo_historial_y_cierre_ganado()
    {
        var o = await Create(Opp());
        o = await Move(o.Id, "qualified");
        o = await Move(o.Id, "proposal");
        Assert.Equal((60, "open"), (o.Probability, o.Status));
        o = await Move(o.Id, "won");
        Assert.Equal(("won", true), (o.Status, o.ClosedAt is not null));
        Assert.Equal(["new", "qualified", "proposal", "won"], o.History.Select(h => h.ToStage));
        Assert.Equal("admin", o.History[^1].Username);

        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/crm/opportunities/{o.Id}/stage", new MoveStageRequest("won", null))).StatusCode);   // misma etapa
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync($"/api/crm/opportunities/{o.Id}/stage", new MoveStageRequest("inexistente", null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.PostAsJsonAsync($"/api/crm/opportunities/{Guid.NewGuid()}/stage", new MoveStageRequest("won", null))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Perdida_exige_motivo_y_cerrada_no_se_edita_hasta_reabrir()
    {
        var o = await Create(Opp());
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync($"/api/crm/opportunities/{o.Id}/stage", new MoveStageRequest("lost", " "))).StatusCode);
        o = await Move(o.Id, "lost", "Eligió a la competencia");
        Assert.Equal(("lost", "Eligió a la competencia"), (o.Status, o.LostReason));

        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PutAsJsonAsync($"/api/crm/opportunities/{o.Id}", Opp("Cambio"))).StatusCode);
        o = await Move(o.Id, "negotiation");                        // reabrir
        Assert.Equal(("open", null, null), (o.Status, o.ClosedAt, o.LostReason));
        var upd = await Admin.PutAsJsonAsync($"/api/crm/opportunities/{o.Id}", Opp("Título nuevo", 20000m));
        var after = (await upd.Content.ReadFromJsonAsync<OpportunityDto>())!;
        Assert.Equal(("Título nuevo", 20000m, "OP-00000001"), (after.Title, after.Amount, after.Number));
    }

    [RequiresPostgresFact]
    public async Task Actividades_se_agregan_y_completan()
    {
        var o = await Create(Opp());
        var res = await Admin.PostAsJsonAsync($"/api/crm/opportunities/{o.Id}/activities", new SaveActivityRequest("call", "Llamar para calificar", DateTimeOffset.UtcNow.AddDays(1), null));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var act = (await res.Content.ReadFromJsonAsync<OpportunityDto>())!.Activities.Single();
        Assert.Null(act.DoneAt);

        var done = (await (await Admin.PostAsync($"/api/crm/opportunities/{o.Id}/activities/{act.Id}/done", null)).Content.ReadFromJsonAsync<OpportunityDto>())!;
        var firstDone = done.Activities.Single().DoneAt;
        Assert.NotNull(firstDone);
        var again = (await (await Admin.PostAsync($"/api/crm/opportunities/{o.Id}/activities/{act.Id}/done", null)).Content.ReadFromJsonAsync<OpportunityDto>())!;
        Assert.Equal(firstDone, again.Activities.Single().DoneAt);   // completar de nuevo no cambia la fecha

        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync($"/api/crm/opportunities/{o.Id}/activities", new SaveActivityRequest("fax", "x", null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync($"/api/crm/opportunities/{o.Id}/activities", new SaveActivityRequest("call", " ", null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.PostAsJsonAsync($"/api/crm/opportunities/{Guid.NewGuid()}/activities", new SaveActivityRequest("call", "x", null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.PostAsync($"/api/crm/opportunities/{o.Id}/activities/{Guid.NewGuid()}/done", null)).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Listado_filtros_y_resumen_del_pipeline()
    {
        var a = await Create(Opp("Alfa", 1000m, prospect: "Cliente A"));
        var b = await Create(Opp("Beta", 2000m, prospect: "Cliente B"));
        var c = await Create(Opp("Gamma", 4000m, prospect: "Cliente C"));
        await Move(b.Id, "proposal");           // 60 %
        await Move(c.Id, "won");

        Assert.Equal(3, (await Admin.GetFromJsonAsync<OpportunitySummary[]>("/api/crm/opportunities"))!.Length);
        Assert.Equal(2, (await Admin.GetFromJsonAsync<OpportunitySummary[]>("/api/crm/opportunities?status=open"))!.Length);
        Assert.Equal("Gamma", (await Admin.GetFromJsonAsync<OpportunitySummary[]>("/api/crm/opportunities?status=won"))!.Single().Title);
        Assert.Equal("Beta", (await Admin.GetFromJsonAsync<OpportunitySummary[]>("/api/crm/opportunities?stage=proposal"))!.Single().Title);
        Assert.Equal("Alfa", (await Admin.GetFromJsonAsync<OpportunitySummary[]>("/api/crm/opportunities?q=cliente%20a"))!.Single().Title);
        Assert.Empty((await Admin.GetFromJsonAsync<OpportunitySummary[]>("/api/crm/opportunities?q=%25"))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.GetAsync("/api/crm/opportunities?status=raro")).StatusCode);
        var p1 = (await Admin.GetFromJsonAsync<OpportunitySummary[]>("/api/crm/opportunities?take=2"))!;
        var p2 = (await Admin.GetFromJsonAsync<OpportunitySummary[]>($"/api/crm/opportunities?take=2&before={p1[^1].Number}"))!;
        Assert.Equal(["OP-00000003", "OP-00000002", "OP-00000001"], p1.Concat(p2).Select(x => x.Number));

        var pipe = (await Admin.GetFromJsonAsync<PipelineRow[]>("/api/crm/pipeline"))!;
        Assert.Equal((1, 1000m, 100m), (pipe.Single(r => r.StageCode == "new").Count, pipe.Single(r => r.StageCode == "new").Amount, pipe.Single(r => r.StageCode == "new").Weighted));
        Assert.Equal(1200m, pipe.Single(r => r.StageCode == "proposal").Weighted);   // 2000 × 60 %
        Assert.Equal(4000m, pipe.Single(r => r.StageCode == "won").Weighted);
        _ = a;
    }

    [RequiresPostgresFact]
    public async Task Permisos_y_auditoria()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync("/api/crm/stages")).StatusCode);
        await Admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("lector", "Lector", [CrmPermissions.Read]));
        await Admin.PostAsJsonAsync("/api/users", new CreateUserRequest("lectora", "Lectora", null, "Clave-Segura-67890", ["lector"]));
        var tok = (await (await Factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("crmt", "lectora", "Clave-Segura-67890"))).Content.ReadFromJsonAsync<TokenResponse>())!;
        var reader = Factory.CreateClient();
        reader.DefaultRequestHeaders.Authorization = new("Bearer", tok.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/crm/pipeline")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/crm/opportunities", Opp())).StatusCode);

        var o = await Create(Opp());
        await Move(o.Id, "qualified");
        var audit = (await Admin.GetFromJsonAsync<AuditEntryDto[]>("/api/audit?action=opportunity"))!;
        Assert.Contains(audit, a => a.Action == "opportunity.create" && a.EntityId == o.Id.ToString());
        Assert.Contains(audit, a => a.Action == "opportunity.stage");
    }
}
