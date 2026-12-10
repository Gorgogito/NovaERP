using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class SupplierNoteTests() : PurchasingTestBase("supnote")
{
    /// <summary>10 unidades a 20 = 200 + IGV 36, recibidas y facturadas.</summary>
    private async Task<PurchaseInvoiceDto> Billed()
    {
        await Prepare();
        var order = await Confirmed(new PurchaseLineInput(Goods, Wh, 10m, 20m, 0m));
        Assert.Equal(HttpStatusCode.Created, (await Receive(order.Id)).StatusCode);
        return await Read<PurchaseInvoiceDto>(await Bill(order.Id));
    }

    private Task<HttpResponseMessage> Note(Guid invoice, string reason, string number, decimal? quantity = null, decimal? amount = null) =>
        Admin.PostAsJsonAsync($"/api/purchasing/invoices/{invoice}/notes",
            new SupplierNoteRequest(reason, "FC01", number, Today, null, null, null, [new SupplierNoteLineInput(1, quantity, amount)]));

    private async Task<decimal> Owed(Guid invoice) =>
        (await Admin.GetFromJsonAsync<OpenItemDto[]>("/api/treasury/open-items?kind=payable&all=true"))!.Single(i => i.SourceId == invoice).Balance;

    private Task<HttpResponseMessage> Undo(Guid note) => Admin.PostAsJsonAsync($"/api/purchasing/notes/{note}/reverse", new ReversePurchaseRequest("Mal registrada"));

    [RequiresPostgresFact]
    public async Task Devolucion_saca_stock_y_reduce_la_deuda_y_se_puede_anular()
    {
        var inv = await Billed();
        var note = await Read<SupplierNoteDto>(await Note(inv.Id, "return", "1", quantity: 4m));
        Assert.Equal((80m, 14.40m, 94.40m, "07"), (note.Taxable, note.Igv, note.Total, note.DocTypeCode));
        Assert.Equal((6m, 120m), ((await Stock())!.Quantity, (await Stock())!.Value));
        Assert.Equal(236m - 94.40m, await Owed(inv.Id));
        Assert.Equal((120m, 36m - 14.40m, -(236m - 94.40m)), (await Balance("601"), await Balance("4011"), await Balance("4212")));
        Assert.Equal(await Balance("201"), -(await Balance("611")));
        Assert.Equal(HttpStatusCode.BadRequest, (await Note(inv.Id, "return", "2", quantity: 7m)).StatusCode);   // quedan 6
        Assert.Equal(HttpStatusCode.Conflict, (await Note(inv.Id, "discount", "1", amount: 10m)).StatusCode);     // mismo número
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/purchasing/invoices/{inv.Id}/reverse", new ReversePurchaseRequest("Anular"))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Undo(note.Id)).StatusCode);
        Assert.Equal(10m, (await Stock())!.Quantity);
        Assert.Equal(236m, await Owed(inv.Id));
        Assert.Equal(HttpStatusCode.Conflict, (await Undo(note.Id)).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Rebaja_y_aumento_reparten_entre_el_stock_que_queda_y_el_costo_de_ventas()
    {
        var inv = await Billed();
        // Se consumen 5 de las 10 unidades: la mitad de cada ajuste ya no está en stock.
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync("/api/inventory/movements",
            new CreateMovementRequest("issue", Today, null, null, [new MovementLineDraft(Goods, Wh, 5m)]))).StatusCode);

        var discount = await Read<SupplierNoteDto>(await Note(inv.Id, "discount", "10", amount: 20m));
        Assert.Equal((5m, 90m), ((await Stock())!.Quantity, (await Stock())!.Value));
        Assert.Equal((180m, -10m), (await Balance("601"), await Balance("691")));
        Assert.Equal(236m - discount.Total, await Owed(inv.Id));

        var increase = await Read<SupplierNoteDto>(await Note(inv.Id, "price_increase", "11", amount: 40m));
        Assert.Equal("08", increase.DocTypeCode);
        Assert.Equal(110m, (await Stock())!.Value);
        Assert.Equal((220m, 10m), (await Balance("601"), await Balance("691")));
        Assert.Equal(236m - discount.Total + increase.Total, await Owed(inv.Id));
    }
}
