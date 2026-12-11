using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.Purchasing.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class SupplierAdvanceTests() : PurchasingTestBase("supadvance")
{
    private Task<HttpResponseMessage> Advance(Guid order, decimal amount, string number) =>
        Admin.PostAsJsonAsync($"/api/purchasing/orders/{order}/advances", new PurchaseAdvanceRequest("F001", number, Today, null, null, amount));

    [RequiresPostgresFact]
    public async Task El_anticipo_va_a_la_422_y_la_factura_final_lo_descuenta()
    {
        await Prepare();
        var order = await Confirmed(new PurchaseLineInput(Goods, Wh, 10, 100m, 0));
        var total = order.Total;
        var res = await Advance(order.Id, 118m, "1");
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var advance = (await res.Content.ReadFromJsonAsync<PurchaseInvoiceDto>())!;
        Assert.Equal((100m, 18m, true), (advance.Taxable, advance.Igv, advance.IsAdvance));
        Assert.Equal(100m, await Balance("422"));
        Assert.Equal(-118m, await Balance("4212"));
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsync($"/api/purchasing/orders/{order.Id}/cancel", null)).StatusCode);

        await Receive(order.Id);
        var billed = await Bill(order.Id);
        Assert.True(billed.StatusCode == HttpStatusCode.Created, await billed.Content.ReadAsStringAsync());
        var final = (await billed.Content.ReadFromJsonAsync<PurchaseInvoiceDto>())!;
        Assert.Equal((total - 118m, 118m), (final.Total, final.AdvanceTotal));
        Assert.Equal(0m, await Balance("422"));
        Assert.Equal(-total, await Balance("4212"));

        // El anticipo aplicado no se anula; al anular la factura vuelve a estar disponible.
        Task<HttpResponseMessage> Reverse(Guid id) => Admin.PostAsJsonAsync($"/api/purchasing/invoices/{id}/reverse", new ReversePurchaseRequest("Registro errado"));
        Assert.Equal(HttpStatusCode.Conflict, (await Reverse(advance.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Reverse(final.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Reverse(advance.Id)).StatusCode);
        Assert.Equal(0m, await Balance("422"));
    }
}
