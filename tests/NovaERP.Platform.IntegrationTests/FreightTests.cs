using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.Purchasing.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class FreightTests() : PurchasingTestBase("freight")
{
    [RequiresPostgresFact]
    public async Task El_flete_sube_el_costo_de_lo_que_queda_y_lo_vendido_va_al_costo_de_ventas()
    {
        await Prepare();
        var order = await Confirmed(new PurchaseLineInput(Goods, Wh, 10, 100m, 0));
        var received = await Read<PurchaseOrderDto>(await Receive(order.Id));
        var receipt = received.Receipts.Single();
        // sale la mitad antes de que llegue la factura del transportista
        Assert.True((await Admin.PostAsJsonAsync("/api/inventory/movements", new CreateMovementRequest("issue", Today, "Venta", null,
            [new MovementLineDraft(Goods, Wh, 5)]))).IsSuccessStatusCode);

        var listed = (await Admin.GetFromJsonAsync<AllocatableReceipt[]>("/api/purchasing/receipts"))!.Single();
        Assert.Equal((receipt.Id, 1000m), (listed.Id, listed.Amount));

        ExpenseRequest Freight(string account, params Guid[] receipts) =>
            new(Supplier, "01", "F009", "1", Today, null, null, account, "Flete de la compra", 200m, true, null, false, Freight: new(receipts));
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/purchasing/expenses", Freight("636", receipt.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/purchasing/expenses", Freight("60911", Guid.NewGuid()))).StatusCode);

        var expense = await Read<ExpenseDto>(await Admin.PostAsJsonAsync("/api/purchasing/expenses", Freight("60911", receipt.Id)));
        Assert.NotNull(expense.InventoryNumber);
        Assert.Equal((5m, 600m), ((await Stock())!.Quantity, (await Stock())!.Value));       // 500 + la mitad del flete
        Assert.Equal(200m, await Balance("60911"));
        Assert.Equal(100m, await Balance("69121"));                                           // la parte ya vendida

        // el flete está en el stock: la recepción no se revierte antes que él
        var reverse = new ReversePurchaseRequest("Error");
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/purchasing/receipts/{receipt.Id}/reverse", reverse)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsJsonAsync($"/api/purchasing/expenses/{expense.Id}/reverse", reverse)).StatusCode);
        Assert.Equal(500m, (await Stock())!.Value);
        Assert.Equal(0m, await Balance("60911"));
        Assert.Equal(0m, await Balance("69121"));
    }
}
