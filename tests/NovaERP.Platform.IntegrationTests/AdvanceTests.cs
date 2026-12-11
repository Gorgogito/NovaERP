using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.OseEmulator;

namespace NovaERP.Platform.IntegrationTests;

public class AdvanceTests() : InvoicingTestBase("advance")
{
    private Task<HttpResponseMessage> Advance(Guid orderId, decimal amount, string series = "F001") =>
        Admin.PostAsJsonAsync($"/api/sales/orders/{orderId}/advance", new AdvanceRequest(series, D, null, amount));

    private async Task<InvoiceDto> Advanced(Guid orderId, decimal amount)
    {
        var res = await Advance(orderId, amount);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<InvoiceDto>())!;
    }

    private async Task<decimal> Balance(string account)
    {
        var tb = (await Admin.GetFromJsonAsync<TrialBalanceDto>("/api/accounting/reports/trial-balance?from=2026-01-01&to=2026-12-31"))!;
        var row = tb.Rows.SingleOrDefault(r => r.AccountCode == account);
        return row is null ? 0 : row.Debit - row.Credit;
    }

    private Task<OrderDto> Order(Guid id) => Admin.GetFromJsonAsync<OrderDto>($"/api/sales/orders/{id}")!;
    private Task<string> Xml(InvoiceDto i) => Admin.GetStringAsync($"/api/einvoicing/documents/{i.Electronic!.DocumentId}/xml");
    private Task<HttpResponseMessage> Cancel(Guid order) => Admin.PostAsync($"/api/sales/orders/{order}/cancel", null);
    private Task<HttpResponseMessage> Void(Guid invoice) => Admin.PostAsJsonAsync($"/api/sales/invoices/{invoice}/void", new VoidRequest("Error de emisión"));
    private Task<HttpResponseMessage> Credit(Guid invoice) =>
        Admin.PostAsJsonAsync($"/api/sales/invoices/{invoice}/credit-notes", new NoteRequest("F001", "01", "Se devuelve el anticipo", D, null));

    [RequiresPostgresFact]
    public async Task La_factura_final_descuenta_el_anticipo_en_importes_asiento_y_XML()
    {
        await Prepare();
        var order = await ConfirmedOrder(10);                                  // 1000 + IGV = 1180
        var advance = await Advanced(order, 236m);
        Assert.Equal((200m, 36m, 236m, true), (advance.Taxable, advance.Igv, advance.Total, advance.IsAdvance));
        Assert.Equal("accepted", advance.Electronic!.Status);
        Assert.Equal(-200m, await Balance("122"));
        Assert.Equal("confirmed", (await Order(order)).Status);
        Assert.Null((await Order(order)).InvoiceId);

        var final = await Issue(order);
        Assert.True(final.Electronic!.Status == "accepted", final.Electronic.ResponseDescription);
        Assert.Equal((800m, 144m, 944m, 236m), (final.Taxable, final.Igv, final.Total, final.AdvanceTotal));
        Assert.Equal(0m, await Balance("122"));
        var xml = await Xml(final);
        Assert.Contains(">236.00</cbc:PrepaidAmount>", xml);
        Assert.Contains(">1180.00</cbc:TaxInclusiveAmount>", xml);
        Assert.Contains(">944.00</cbc:PayableAmount>", xml);
        Assert.Contains("AllowanceChargeReasonCode>04<", xml);
        Assert.Contains(advance.Number, xml);
        var applied = Assert.Single((await Order(order)).Advances!);
        Assert.True(applied.Applied);
        Assert.Equal(final.Id, (await Order(order)).InvoiceId);
    }

    [RequiresPostgresFact]
    public async Task Los_anticipos_no_alcanzan_el_total_y_atan_el_pedido()
    {
        await Prepare();
        var order = await ConfirmedOrder(10);
        Assert.Equal(HttpStatusCode.Conflict, (await Advance(order, 1180m)).StatusCode);          // el total completo
        var first = await Advanced(order, 590m);
        Assert.Equal(HttpStatusCode.Conflict, (await Advance(order, 590m)).StatusCode);           // sumaría el total
        Assert.Equal(HttpStatusCode.Conflict, (await Cancel(order)).StatusCode);

        var final = await Issue(order);
        Assert.Equal(HttpStatusCode.Conflict, (await Void(first.Id)).StatusCode);                 // ya descontado
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(first.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(final.Id)).StatusCode);               // sin notas sobre la factura con anticipos
        Assert.Equal(HttpStatusCode.Conflict, (await Advance(order, 10m)).StatusCode);            // pedido ya facturado
    }

    [RequiresPostgresFact]
    public async Task El_anticipo_se_devuelve_con_nota_de_credito_total_y_el_pedido_se_puede_cancelar()
    {
        await Prepare();
        var order = await ConfirmedOrder(10);
        var advance = await Advanced(order, 118m);
        var res = await Credit(advance.Id);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        Assert.Equal(0m, await Balance("122"));
        Assert.True(Assert.Single((await Order(order)).Advances!).Reverted);
        Assert.Equal(HttpStatusCode.OK, (await Cancel(order)).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task La_factura_final_rechazada_se_reemite_con_sus_anticipos()
    {
        await Prepare();
        var order = await ConfirmedOrder(10);
        await Advanced(order, 236m);
        Ose.InjectNext(new Fault.Reject("EMU-900", "Rechazo de prueba"));
        var rejected = await Issue(order);
        var res = await Admin.PostAsJsonAsync($"/api/sales/invoices/{rejected.Id}/reissue", new ReissueRequest());
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var again = (await res.Content.ReadFromJsonAsync<InvoiceDto>())!;
        Assert.True(again.Electronic!.Status == "accepted", again.Electronic.ResponseDescription);
        Assert.Equal((944m, 236m), (again.Total, again.AdvanceTotal));
        Assert.Contains(">236.00</cbc:PrepaidAmount>", await Xml(again));
        Assert.Equal(0m, await Balance("122"));
    }
}
