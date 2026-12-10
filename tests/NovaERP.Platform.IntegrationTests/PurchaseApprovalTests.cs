using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NovaERP.Modules.Approvals.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Purchasing.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class PurchaseApprovalTests() : PurchasingTestBase("purapv")
{
    private const string Pw = "Clave-Segura-67890";

    private async Task<HttpClient> Manager()
    {
        await Admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("gerente", "Gerente", [ApprovalsPermissions.Read, ApprovalsPermissions.Decide]));
        await Admin.PostAsJsonAsync("/api/users", new CreateUserRequest("bob", "bob", null, Pw, ["gerente"]));
        var tok = (await (await Factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("purapv", "bob", Pw))).Content.ReadFromJsonAsync<TokenResponse>())!;
        var c = Factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok.AccessToken);
        return c;
    }

    [RequiresPostgresFact]
    public async Task Orden_sobre_el_monto_espera_aprobacion_y_editarla_reinicia_el_proceso()
    {
        await Prepare();
        var bob = await Manager();
        var template = await Admin.PostAsJsonAsync("/api/approvals/templates",
            new SaveTemplateRequest("purchasing.order", "Compras grandes", true, 100m, null, null, [new(1, ["role:gerente"], 1)]));
        Assert.True(template.StatusCode == HttpStatusCode.Created, await template.Content.ReadAsStringAsync());

        var order = await Confirmed(new PurchaseLineInput(Goods, Wh, 10m, 20m, 0m));
        Assert.Equal(PurchaseStatuses.PendingApproval, order.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Receive(order.Id)).StatusCode);

        // editar vuelve a borrador y anula la solicitud anterior
        var edited = await Read<PurchaseOrderDto>(await Admin.PutAsJsonAsync($"/api/purchasing/orders/{order.Id}",
            new SavePurchaseOrderRequest(Supplier, Today, null, null, [new PurchaseLineInput(Goods, Wh, 20m, 20m, 0m)])));
        Assert.Equal((PurchaseStatuses.Draft, order.Number), (edited.Status, edited.Number));
        Assert.Equal(HttpStatusCode.Conflict, (await bob.PostAsJsonAsync($"/api/approvals/requests/{order.ApprovalRequestId}/decide", new DecideRequest("approve", null))).StatusCode);

        var pending = await Read<PurchaseOrderDto>(await Admin.PostAsync($"/api/purchasing/orders/{order.Id}/confirm", null));
        Assert.Equal(PurchaseStatuses.PendingApproval, pending.Status);
        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsJsonAsync($"/api/approvals/requests/{pending.ApprovalRequestId}/decide", new DecideRequest("approve", null))).StatusCode);
        var confirmed = await Read<PurchaseOrderDto>(await Admin.PostAsync($"/api/purchasing/orders/{order.Id}/confirm", null));
        Assert.Equal(PurchaseStatuses.Confirmed, confirmed.Status);
        Assert.Equal(HttpStatusCode.Created, (await Receive(order.Id)).StatusCode);
    }
}
