using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class SalesCurrencyTests() : InvoicingTestBase("fxsales")
{
    private async Task Rate(DateOnly date, decimal buy, decimal sell) =>
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", date, buy, sell, "SBS"))).StatusCode);

    private async Task<decimal> Balance(string account)
    {
        var tb = (await Admin.GetFromJsonAsync<TrialBalanceDto>("/api/accounting/reports/trial-balance?from=2026-01-01&to=2026-12-31"))!;
        var row = tb.Rows.SingleOrDefault(r => r.AccountCode == account);
        return row is null ? 0 : row.Debit - row.Credit;
    }

    private async Task<Guid> DollarOrder()
    {
        var res = await Admin.PostAsJsonAsync("/api/sales/orders", new SaveOrderRequest("order", Customer, D, null, null, [new OrderLineInput(Goods, Wh, 1, 100m, 0)], "USD"));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var o = (await res.Content.ReadFromJsonAsync<OrderDto>())!;
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/sales/orders/{o.Id}/confirm", null)).StatusCode);
        return o.Id;
    }

    [RequiresPostgresFact]
    public async Task Factura_en_dolares_se_contabiliza_en_soles_y_el_cobro_reconoce_la_diferencia()
    {
        await Prepare();
        await Rate(D, 3.50m, 3.60m);
        var order = await DollarOrder();
        var invoice = await Issue(order);
        Assert.Equal(("USD", 3.60m, 118m), (invoice.CurrencyCode, invoice.ExchangeRate, invoice.Total));
        Assert.True(invoice.Electronic!.Status == "accepted", invoice.Electronic.ResponseDescription);
        var xml = await Admin.GetStringAsync($"/api/einvoicing/documents/{invoice.Electronic.DocumentId}/xml");
        Assert.Contains("DOLARES AMERICANOS", xml);
        var months = (await Admin.GetFromJsonAsync<SalesMonth[]>("/api/sales/summary?months=24"))!;
        Assert.Equal((424.80m, 1), months.Where(m => m.Month == "2026-12").Select(m => (m.Total, m.Documents)).Single());   // en soles
        Assert.Equal(24, months.Length);

        var receivable = (await Admin.GetFromJsonAsync<OpenItemDto[]>("/api/treasury/open-items?kind=receivable"))!.Single();
        Assert.Equal(("USD", 118m), (receivable.CurrencyCode, receivable.Balance));

        var res = await Admin.PostAsJsonAsync("/api/treasury/accounts", new SaveCashAccountRequest("BCOUSD", "Banco dólares", "bank", "1041", null, null, true, "USD"));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var bank = (await res.Content.ReadFromJsonAsync<CashAccountDto>())!;
        // Cobro de la mitad a 3.70: 59 × 3.70 = 218.30 contra 59 × 3.60 = 212.40
        var paid = await Admin.PostAsJsonAsync("/api/treasury/payments", new PaymentRequest(D, bank.Id, "transfer", null, [new PaymentLineInput(receivable.Id, 59m)], ExchangeRate: 3.70m));
        Assert.True(paid.StatusCode == HttpStatusCode.Created, await paid.Content.ReadAsStringAsync());
        var payment = (await paid.Content.ReadFromJsonAsync<PaymentDto>())!;
        Assert.Equal(("USD", 59m, 3.70m), (payment.CurrencyCode, payment.Amount, payment.ExchangeRate));   // la pantalla muestra la moneda del pago
        Assert.Equal(-5.90m, await Balance("776"));
        Assert.Equal(218.30m, await Balance("1041"));

        // Cierre: activos a compra (3.50): saldo 59 USD en libros 212.40 → 206.50; banco 59 USD en libros 218.30 → 206.50
        var closing = await Admin.PostAsJsonAsync("/api/treasury/revaluation", new RevaluationRequest(D));
        Assert.True(closing.StatusCode == HttpStatusCode.OK, await closing.Content.ReadAsStringAsync());
        var result = (await closing.Content.ReadFromJsonAsync<RevaluationResult>())!;
        Assert.Equal((0m, 17.70m), (result.Gain, result.Loss));
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/treasury/revaluation", new RevaluationRequest(D))).StatusCode);

        // El resto al mismo tipo de origen: sin nueva diferencia, y el saldo en soles queda en cero.
        var rest = await Admin.PostAsJsonAsync("/api/treasury/payments", new PaymentRequest(D, bank.Id, "transfer", null, [new PaymentLineInput(receivable.Id, 59m)], ExchangeRate: 3.60m));
        Assert.True(rest.StatusCode == HttpStatusCode.Created, await rest.Content.ReadAsStringAsync());
        Assert.Equal(-5.90m, await Balance("776"));              // el cierre quedó extornado
        Assert.Equal(0m, await Balance("676"));
    }

    [RequiresPostgresFact]
    public async Task Sin_tipo_de_cambio_no_se_factura_y_no_se_mezclan_monedas()
    {
        await Prepare();
        var res = await Admin.PostAsJsonAsync("/api/sales/orders", new SaveOrderRequest("order", Customer, D, null, null, [new OrderLineInput(Goods, Wh, 1, null, 0)], "USD"));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);                          // el precio de lista está en soles
        await Rate(D, 3.50m, 3.60m);
        var invoice = await Issue(await DollarOrder());
        var item = (await Admin.GetFromJsonAsync<OpenItemDto[]>("/api/treasury/open-items?kind=receivable"))!.Single();
        var pen = (await (await Admin.PostAsJsonAsync("/api/treasury/accounts", new SaveCashAccountRequest("BCO", "Banco soles", "bank", "1041", null, null, true))).Content.ReadFromJsonAsync<CashAccountDto>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/treasury/payments", new PaymentRequest(D, pen.Id, "transfer", null, [new PaymentLineInput(item.Id, invoice.Total)]))).StatusCode);
    }
}

public class PurchaseCurrencyTests() : PurchasingTestBase("fxbuy")
{
    [RequiresPostgresFact]
    public async Task La_compra_en_dolares_ingresa_al_costo_en_soles_y_salda_la_recepcion()
    {
        await Prepare();
        var yesterday = Today.AddDays(-1);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", yesterday, 3.50m, 3.60m, "SBS"))).StatusCode);
        var created = await Admin.PostAsJsonAsync("/api/purchasing/orders", new SavePurchaseOrderRequest(Supplier, yesterday, null, null, [new PurchaseLineInput(Goods, Wh, 10, 10m, 0)], "USD"));
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var order = (await created.Content.ReadFromJsonAsync<PurchaseOrderDto>())!;
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/purchasing/orders/{order.Id}/confirm", null)).StatusCode);
        var received = await Admin.PostAsJsonAsync($"/api/purchasing/orders/{order.Id}/receipts", new ReceiptRequest(yesterday, null, null));
        Assert.True(received.StatusCode == HttpStatusCode.Created, await received.Content.ReadAsStringAsync());
        Assert.Equal(360m, (await Stock())!.Value);                                       // 100 USD × 3.60
        Assert.Equal(-360m, await Balance("4211"));

        // La factura es de hoy, a 3.70: se debe 118 × 3.70 = 436.60 y la diferencia con la recepción es pérdida.
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", Today, 3.60m, 3.70m, "SBS"))).StatusCode);
        var billed = await Bill(order.Id);
        Assert.True(billed.StatusCode == HttpStatusCode.Created, await billed.Content.ReadAsStringAsync());
        var invoice = (await billed.Content.ReadFromJsonAsync<PurchaseInvoiceDto>())!;
        Assert.Equal(("USD", 118m, 3.70m), (invoice.CurrencyCode, invoice.Total, invoice.ExchangeRate));
        Assert.Equal(0m, await Balance("4211"));
        Assert.Equal(-436.60m, await Balance("4212"));
        Assert.Equal(10m, await Balance("676"));
    }
}
