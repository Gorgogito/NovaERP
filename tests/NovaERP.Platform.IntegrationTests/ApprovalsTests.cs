using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovaERP.Modules.Approvals;
using NovaERP.Modules.Approvals.Contracts;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class ApprovalRulesTests
{
    private static Dictionary<string, decimal> F(decimal amount, decimal? disc = null) =>
        disc is null ? new() { ["amount"] = amount } : new() { ["amount"] = amount, ["discount_pct"] = disc.Value };

    [Fact] public void Condicion_de_monto_incluye_el_minimo_y_excluye_el_maximo()
    {
        Assert.True(Rules.Matches(1000m, null, null, F(1000m)));
        Assert.False(Rules.Matches(1000m, null, null, F(999.99m)));
        Assert.True(Rules.Matches(1000m, 5000m, null, F(4999.99m)));
        Assert.False(Rules.Matches(1000m, 5000m, null, F(5000m)));
    }
    [Fact] public void Condicion_de_descuento_y_hecho_faltante()
    {
        Assert.True(Rules.Matches(null, null, 10m, F(1m, 10m)));
        Assert.False(Rules.Matches(null, null, 10m, F(1m, 9.9m)));
        Assert.False(Rules.Matches(null, null, 10m, F(1m)));           // sin el hecho no se cumple
        Assert.False(Rules.Matches(100m, null, null, new Dictionary<string, decimal>()));
        Assert.True(Rules.Matches(100m, null, 10m, F(200m, 15m)));     // todas las condiciones a la vez
        Assert.False(Rules.Matches(100m, null, 10m, F(200m, 5m)));
    }
    [Fact] public void Aprobadores_validos_e_invalidos()
    {
        Assert.True(Rules.TryParseApprover($"user:{Guid.NewGuid()}", out _, out _));
        Assert.True(Rules.TryParseApprover("role:gerente", out _, out _));
        foreach (var bad in new[] { "user:no-guid", "role:", "admin", "group:x", ":x", "" }) Assert.False(Rules.TryParseApprover(bad, out _, out _));
    }
    [Fact] public void Elegibilidad_por_usuario_o_rol()
    {
        var me = Guid.NewGuid();
        Assert.True(Rules.IsEligible([$"user:{me}"], me, []));
        Assert.True(Rules.IsEligible(["role:gerente"], me, ["gerente"]));
        Assert.False(Rules.IsEligible(["role:gerente"], me, ["vendedor"]));
        Assert.False(Rules.IsEligible([$"user:{Guid.NewGuid()}"], me, ["gerente"]));
    }
    [Fact] public void Hash_de_hechos_es_estable_y_sensible_a_cambios()
    {
        Assert.Equal(Rules.FactsHash(F(100m, 5m)), Rules.FactsHash(new Dictionary<string, decimal> { ["discount_pct"] = 5m, ["amount"] = 100.00m }));
        Assert.NotEqual(Rules.FactsHash(F(100m)), Rules.FactsHash(F(100.01m)));
    }
    [Fact] public void Etapa_actual_es_la_primera_incompleta()
    {
        var stages = new[] { (1, 1), (2, 2) };
        Assert.Equal(1, Store.CurrentSeq(stages, []));
        Assert.Equal(2, Store.CurrentSeq(stages, [(1, "approve")]));
        Assert.Equal(2, Store.CurrentSeq(stages, [(1, "approve"), (2, "approve")]));
        Assert.Null(Store.CurrentSeq(stages, [(1, "approve"), (2, "approve"), (2, "approve")]));
    }
    [Fact] public void Plantilla_valida_sin_condiciones_se_rechaza()
    {
        var ok = new SaveTemplateRequest("sales.order", "Pedidos grandes", true, 1000m, null, null, [new(1, ["role:gerente"], 1)]);
        Assert.Null(Rules.ValidateTemplate(ok));
        Assert.NotNull(Rules.ValidateTemplate(ok with { AmountMin = null }));                                   // sin condiciones
        Assert.NotNull(Rules.ValidateTemplate(ok with { AmountMax = 500m }));                                   // rango invertido
        Assert.NotNull(Rules.ValidateTemplate(ok with { Stages = [new(2, ["role:g"], 1)] }));                   // etapas con salto
        Assert.NotNull(Rules.ValidateTemplate(ok with { Stages = [new(1, ["xx"], 1)] }));                       // aprobador inválido
        Assert.NotNull(Rules.ValidateTemplate(ok with { Stages = [new(1, [$"user:{Guid.NewGuid()}"], 2)] }));   // exige más de los que hay
        Assert.NotNull(Rules.ValidateTemplate(ok with { Stages = [] }));
    }
}

public class ApprovalsApiTests() : TenantApiTestBase("apv")
{
    private const string Pw = "Clave-Segura-67890";
    private const string DocType = "sales.order";

    private async Task<HttpClient> UserClient(string username, params string[] roles)
    {
        await Admin.PostAsJsonAsync("/api/users", new CreateUserRequest(username, username, null, Pw, roles));
        var tok = (await (await Factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("apv", username, Pw))).Content.ReadFromJsonAsync<TokenResponse>())!;
        var c = Factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok.AccessToken);
        return c;
    }

    private async Task Roles()
    {
        await Admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("gerente", "Gerente", [ApprovalsPermissions.Read, ApprovalsPermissions.Decide]));
        await Admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("vendedor", "Vendedor", [ApprovalsPermissions.Read, ApprovalsPermissions.Decide]));
    }

    private async Task<TemplateDto> Template(SaveTemplateRequest r)
    {
        var res = await Admin.PostAsJsonAsync("/api/approvals/templates", r);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<TemplateDto>())!;
    }

    private async Task<ApprovalOutcome> Evaluate(Guid docId, decimal amount, decimal? discount = null, string by = "ana", Guid? byId = null)
    {
        var facts = new Dictionary<string, decimal> { ["amount"] = amount };
        if (discount is not null) facts["discount_pct"] = discount.Value;
        await using var conn = new NpgsqlConnection(TenantConn);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var res = await Factory.Services.GetRequiredService<IApprovalGate>().EvaluateAsync(conn, tx, new(DocType, docId, "PED-1", byId, by, facts));
        await tx.CommitAsync();
        return res;
    }

    private static Task<HttpResponseMessage> Decide(HttpClient c, Guid id, string decision, string? comment = null) =>
        c.PostAsJsonAsync($"/api/approvals/requests/{id}/decide", new DecideRequest(decision, comment));

    private static TemplateStageDto S(int no, string[] approvers, int required) => new(no, approvers, required);
    private static SaveTemplateRequest Big(params TemplateStageDto[] stages) => new(DocType, "Pedidos grandes", true, 1000m, null, null, stages);

    [RequiresPostgresFact]
    public async Task Sin_plantillas_o_bajo_el_umbral_no_se_requiere_aprobacion()
    {
        await Roles();
        Assert.Equal(ApprovalStates.NotRequired, (await Evaluate(Guid.NewGuid(), 99999m)).State);          // sin plantillas
        await Template(Big(S(1, ["role:gerente"], 1)));
        Assert.Equal(ApprovalStates.NotRequired, (await Evaluate(Guid.NewGuid(), 999.99m)).State);
        Assert.Equal(ApprovalStates.Pending, (await Evaluate(Guid.NewGuid(), 1000m)).State);
    }

    [RequiresPostgresFact]
    public async Task Flujo_completo_aprobar_y_reutilizar_mientras_no_cambie_el_documento()
    {
        await Roles();
        var ana = await UserClient("ana", "vendedor"); var bob = await UserClient("bob", "gerente");
        await Template(Big(S(1, ["role:gerente"], 1)));
        var doc = Guid.NewGuid();
        var o1 = await Evaluate(doc, 5000m);
        Assert.Equal(ApprovalStates.Pending, o1.State);
        Assert.Equal(o1.RequestId, (await Evaluate(doc, 5000m)).RequestId);                    // misma solicitud

        var res = await Decide(bob, o1.RequestId!.Value, "approve", "ok");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("approved", (await res.Content.ReadFromJsonAsync<RequestDetail>())!.Summary.Status);
        Assert.Equal(ApprovalStates.Approved, (await Evaluate(doc, 5000m)).State);

        var changed = await Evaluate(doc, 6000m);                                              // el documento cambió: nueva aprobación
        Assert.Equal(ApprovalStates.Pending, changed.State);
        Assert.NotEqual(o1.RequestId, changed.RequestId);
        _ = ana;
    }

    [RequiresPostgresFact]
    public async Task El_autor_no_aprueba_lo_propio_ni_quien_no_es_aprobador()
    {
        await Roles();
        var ana = await UserClient("ana", "gerente");            // ana es gerente pero es la autora
        var vic = await UserClient("vic", "vendedor");           // vic tiene permiso de decidir pero no es aprobador de la etapa
        await Template(Big(S(1, ["role:gerente"], 1)));
        var anaId = (await ana.GetFromJsonAsync<MeResponse>("/api/me"))!.UserId;
        var o = await Evaluate(Guid.NewGuid(), 5000m, by: "ana", byId: anaId);

        Assert.Equal(HttpStatusCode.Forbidden, (await Decide(ana, o.RequestId!.Value, "approve")).StatusCode);   // autora
        Assert.Equal(HttpStatusCode.Forbidden, (await Decide(vic, o.RequestId!.Value, "approve")).StatusCode);   // no es de la etapa
        Assert.Equal(HttpStatusCode.NotFound, (await Decide(ana, Guid.NewGuid(), "approve")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Decide(ana, o.RequestId!.Value, "quizas")).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Rechazo_exige_comentario_cierra_la_solicitud_y_permite_reintentar()
    {
        await Roles();
        var bob = await UserClient("bob", "gerente");
        await Template(Big(S(1, ["role:gerente"], 1)));
        var doc = Guid.NewGuid();
        var o = await Evaluate(doc, 5000m);
        Assert.Equal(HttpStatusCode.BadRequest, (await Decide(bob, o.RequestId!.Value, "reject")).StatusCode);             // sin comentario
        var res = await Decide(bob, o.RequestId.Value, "reject", "Descuento excesivo");
        Assert.Equal("rejected", (await res.Content.ReadFromJsonAsync<RequestDetail>())!.Summary.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(bob, o.RequestId.Value, "approve")).StatusCode);                // ya cerrada

        var again = await Evaluate(doc, 5000m);                                                                              // reintento = solicitud nueva
        Assert.Equal(ApprovalStates.Pending, again.State);
        Assert.NotEqual(o.RequestId, again.RequestId);
    }

    [RequiresPostgresFact]
    public async Task Etapas_secuenciales_y_varias_aprobaciones_por_etapa()
    {
        await Roles();
        var bob = await UserClient("bob", "gerente"); var carol = await UserClient("carol", "gerente"); var vic = await UserClient("vic", "vendedor");
        var vicId = (await vic.GetFromJsonAsync<MeResponse>("/api/me"))!.UserId;
        // etapa 1: vic (usuario); etapa 2: 2 gerentes
        await Template(Big(S(1, [$"user:{vicId}"], 1), S(2, ["role:gerente"], 2)));
        var o = await Evaluate(Guid.NewGuid(), 5000m);
        var id = o.RequestId!.Value;

        Assert.Equal(HttpStatusCode.Forbidden, (await Decide(bob, id, "approve")).StatusCode);                    // aún en etapa 1
        Assert.Equal(HttpStatusCode.OK, (await Decide(vic, id, "approve")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Decide(vic, id, "approve")).StatusCode);                    // vic ya no es de la etapa 2
        var r1 = (await (await Decide(bob, id, "approve")).Content.ReadFromJsonAsync<RequestDetail>())!;
        Assert.Equal("pending", r1.Summary.Status);                                                                // falta 1 de 2
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(bob, id, "approve")).StatusCode);                     // bob no decide dos veces
        var r2 = (await (await Decide(carol, id, "approve")).Content.ReadFromJsonAsync<RequestDetail>())!;
        Assert.Equal("approved", r2.Summary.Status);
        Assert.Equal(["approved", "approved"], r2.Stages.Select(s => s.Status));
    }

    [RequiresPostgresFact]
    public async Task Varias_plantillas_aplicables_suman_sus_etapas()
    {
        await Roles();
        var bob = await UserClient("bob", "gerente");
        await Template(Big(S(1, ["role:gerente"], 1)));
        await Template(new(DocType, "Descuento alto", true, null, null, 10m, [new(1, ["role:gerente"], 1)]));
        var one = await Evaluate(Guid.NewGuid(), 5000m, discount: 2m);
        var both = await Evaluate(Guid.NewGuid(), 5000m, discount: 15m);
        Assert.Single((await Admin.GetFromJsonAsync<RequestDetail>($"/api/approvals/requests/{one.RequestId}"))!.Stages);
        var d = (await Admin.GetFromJsonAsync<RequestDetail>($"/api/approvals/requests/{both.RequestId}"))!;
        Assert.Equal(["Pedidos grandes", "Descuento alto"], d.Stages.Select(s => s.TemplateName));
        _ = bob;
    }

    [RequiresPostgresFact]
    public async Task Cancelar_la_pendiente_y_bandeja_del_aprobador()
    {
        await Roles();
        var ana = await UserClient("ana", "gerente"); var bob = await UserClient("bob", "gerente");
        await Template(Big(S(1, ["role:gerente"], 1)));
        var anaId = (await ana.GetFromJsonAsync<MeResponse>("/api/me"))!.UserId;
        var doc = Guid.NewGuid();
        var o = await Evaluate(doc, 5000m, by: "ana", byId: anaId);

        Assert.Single((await bob.GetFromJsonAsync<RequestSummary[]>("/api/approvals/inbox"))!);        // bob la ve
        Assert.Empty((await ana.GetFromJsonAsync<RequestSummary[]>("/api/approvals/inbox"))!);         // la autora no
        Assert.Single((await ana.GetFromJsonAsync<RequestSummary[]>("/api/approvals/requests?mine=true"))!);

        await using (var conn = new NpgsqlConnection(TenantConn))
        {
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await Factory.Services.GetRequiredService<IApprovalGate>().CancelPendingAsync(conn, tx, DocType, doc);
            await tx.CommitAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(bob, o.RequestId!.Value, "approve")).StatusCode);
        Assert.Empty((await bob.GetFromJsonAsync<RequestSummary[]>("/api/approvals/inbox"))!);
        Assert.Equal("cancelled", (await Admin.GetFromJsonAsync<RequestDetail>($"/api/approvals/requests/{o.RequestId}"))!.Summary.Status);
    }

    [RequiresPostgresFact]
    public async Task Evaluaciones_concurrentes_comparten_una_sola_solicitud_pendiente()
    {
        await Roles();
        await Template(Big(S(1, ["role:gerente"], 1)));
        var doc = Guid.NewGuid();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Evaluate(doc, 5000m)));
        Assert.All(results, r => Assert.Equal(ApprovalStates.Pending, r.State));
        Assert.Single(results.Select(r => r.RequestId).Distinct());
    }

    [RequiresPostgresFact]
    public async Task Validacion_de_plantillas_en_la_api_y_permisos()
    {
        await Roles();
        var vic = await UserClient("vic", "vendedor");
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/approvals/templates", Big(S(1, ["role:noexiste"], 1)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/approvals/templates", Big(S(1, [$"user:{Guid.NewGuid()}"], 1)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/approvals/templates", Big() with { AmountMin = null })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.PutAsJsonAsync($"/api/approvals/templates/{Guid.NewGuid()}", Big(S(1, ["role:gerente"], 1)))).StatusCode);

        var t = await Template(Big(S(1, ["role:gerente"], 1)));
        var upd = await Admin.PutAsJsonAsync($"/api/approvals/templates/{t.Id}", Big(S(1, ["role:gerente"], 1), S(2, ["role:vendedor"], 1)) with { IsActive = false });
        var after = (await upd.Content.ReadFromJsonAsync<TemplateDto>())!;
        Assert.Equal((false, 2), (after.IsActive, after.Stages.Count));
        Assert.Equal(ApprovalStates.NotRequired, (await Evaluate(Guid.NewGuid(), 5000m)).State);       // plantilla inactiva no aplica

        Assert.Equal(HttpStatusCode.Forbidden, (await vic.PostAsJsonAsync("/api/approvals/templates", Big(S(1, ["role:gerente"], 1)))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync("/api/approvals/templates")).StatusCode);
        var audit = (await Admin.GetFromJsonAsync<AuditEntryDto[]>("/api/audit?action=approval_template"))!;
        Assert.Contains(audit, a => a.Action == "approval_template.create");
    }
}
