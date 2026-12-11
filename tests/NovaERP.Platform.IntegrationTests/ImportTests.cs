using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class ImportTests() : PurchasingTestBase("imports")
{
    private async Task<Guid> Partner(string docType, string? number, string name) =>
        (await (await Admin.PostAsJsonAsync("/api/masterdata/partners", new SavePartnerRequest(false, true, docType, number, name, null, null, null, null, 0, 0m, "PEN", true, null))).Content.ReadFromJsonAsync<PartnerDto>())!.Id;

    [RequiresPostgresFact]
    public async Task La_DAM_ingresa_al_costo_puesto_en_almacen_y_deja_las_dos_deudas()
    {
        await Prepare();
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", Today, 3.50m, 3.60m, "SBS"))).StatusCode);
        var foreigner = await Partner("0", null, "Foreign Supplier Ltd");
        var agent = await Partner("6", "20131312955", "Agente de Aduana SAC");
        var created = await Admin.PostAsJsonAsync("/api/purchasing/orders", new SavePurchaseOrderRequest(foreigner, Today, null, null, [new PurchaseLineInput(Goods, Wh, 10, 10m, 0)], "USD"));
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var order = (await created.Content.ReadFromJsonAsync<PurchaseOrderDto>())!;
        Assert.Equal((0m, 100m), (order.Igv, order.Total));                           // sin IGV peruano en la orden al exterior
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/purchasing/orders/{order.Id}/confirm", null)).StatusCode);

        // FOB 100 USD, flete y seguro 20 USD, arancel 30, IGV 85.32, percepción 19.60
        var res = await Admin.PostAsJsonAsync($"/api/purchasing/orders/{order.Id}/imports",
            new ImportRequest("118", "123456", Today, agent, "INV-9", Today, 20m, 30m, 85.32m, 19.60m, null));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var after = (await res.Content.ReadFromJsonAsync<PurchaseOrderDto>())!;
        var import = Assert.Single(after.Imports!);
        Assert.Equal((462m, 134.92m), (import.LandedCost, import.TaxesPayable));          // 360 + 72 + 30
        Assert.Contains("difiere del 18 %", import.Warning);                            // IGV digitado 85.32 contra 83.16 del 18 % de 462
        Assert.Equal("closed", after.Status);
        Assert.Equal(462m, (await Stock())!.Value);
        // Los costos vinculados van por concepto (B2): flete y seguro 72 a 60911 y aranceles 30 a 60913.
        Assert.Equal((360m, 72m, 30m, 85.32m, 19.60m), (await Balance("6011"), await Balance("60911"), await Balance("60913"), await Balance("40111"), await Balance("40113")));
        Assert.Equal(-(432m + 134.92m), await Balance("4212"));
        var payables = (await Admin.GetFromJsonAsync<OpenItemDto[]>("/api/treasury/open-items?kind=payable"))!;
        Assert.Equal([("PEN", 134.92m), ("USD", 120m)], payables.Select(p => (p.CurrencyCode, p.Balance)).OrderBy(x => x.CurrencyCode));

        // La misma DAM (aduana, año y número) no se registra dos veces: responde 409 con mensaje, no un error del servidor.
        var second = (await (await Admin.PostAsJsonAsync("/api/purchasing/orders", new SavePurchaseOrderRequest(foreigner, Today, null, null, [new PurchaseLineInput(Goods, Wh, 1, 10m, 0)], "USD"))).Content.ReadFromJsonAsync<PurchaseOrderDto>())!;
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/purchasing/orders/{second.Id}/confirm", null)).StatusCode);
        var again = await Admin.PostAsJsonAsync($"/api/purchasing/orders/{second.Id}/imports", new ImportRequest("118", "123456", Today, agent, "INV-10", Today, 0m, 0m, 0m, 0m, null));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("ya está registrada", await again.Content.ReadAsStringAsync());

        // La percepción de esa DAM ya está en la deuda de aduana: pagarla otra vez como percepción de importación la contaría doble.
        var cash = await Admin.CashAccount();
        var dup = await Admin.PostAsJsonAsync("/api/treasury/import-perceptions", new ImportPerceptionRequest(null, cash.Id, $"118-{Today.Year}-123456", 19.60m));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Contains("ya está registrada en Compras", await dup.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync("/api/treasury/import-perceptions", new ImportPerceptionRequest(null, cash.Id, $"118-{Today.Year}-999999", 19.60m))).StatusCode);   // una DAM ajena sí

        // Sus piezas no se anulan sueltas; la importación entera sí.
        var reason = new ReversePurchaseRequest("DAM errada");
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/purchasing/receipts/{after.Receipts[0].Id}/reverse", reason)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/purchasing/invoices/{after.Invoices[0].Id}/reverse", reason)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsJsonAsync($"/api/purchasing/imports/{import.Id}/reverse", reason)).StatusCode);
        Assert.Equal((0m, 0m), (await Balance("4212"), await Balance("40111")));
        Assert.Empty((await Admin.GetFromJsonAsync<OpenItemDto[]>("/api/treasury/open-items?kind=payable"))!);
    }

    [RequiresPostgresFact]
    public async Task Seguro_por_separado_tributos_a_SUNAT_y_fecha_de_pago_del_IGV()
    {
        await Prepare();
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/exchange-rates", new SaveExchangeRateRequest("USD", Today, 3.50m, 3.60m, "SBS"))).StatusCode);
        var foreigner = await Partner("0", null, "Foreign Supplier Ltd");
        var sunat = await Partner("6", "20131312955", "SUNAT - aduanas");
        var created = await Admin.PostAsJsonAsync("/api/purchasing/orders", new SavePurchaseOrderRequest(foreigner, Today, null, null, [new PurchaseLineInput(Goods, Wh, 10, 10m, 0)], "USD"));
        var order = (await created.Content.ReadFromJsonAsync<PurchaseOrderDto>())!;
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/purchasing/orders/{order.Id}/confirm", null)).StatusCode);

        // Flete y seguro 20 USD, de los que 5 son seguro; los tributos se pagan directo a SUNAT y el IGV se pagó el mes anterior.
        var paidOn = Today.AddMonths(-1);
        var res = await Admin.PostAsJsonAsync($"/api/purchasing/orders/{order.Id}/imports",
            new ImportRequest("118", "123457", Today, sunat, "INV-11", Today, 20m, 30m, 83.16m, 0m, null, Insurance: 5m, IgvPaidDate: paidOn, CustomsPaidTo: "sunat"));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var import = Assert.Single((await res.Content.ReadFromJsonAsync<PurchaseOrderDto>())!.Imports!);
        Assert.Equal((54m, 18m, 30m), (await Balance("60911"), await Balance("60912"), await Balance("60913")));      // flete 15 USD, seguro 5 USD, aranceles
        Assert.Equal(-(30m + 83.16m), await Balance("40151"));                                                       // los tributos quedan en la cuenta de derechos aduaneros
        Assert.Contains("crédito fiscal y el registro de compras van en ese mes", import.Warning);
        Assert.Null(import.Warning is { } w && w.Contains("difiere del 18 %") ? w : null);                          // 83.16 = 18 % de 462

        // El IGV mal digitado solo avisa; una conversión desproporcionada se rechaza.
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync($"/api/purchasing/orders/{order.Id}/imports",
            new ImportRequest("118", "123458", Today, sunat, "INV-12", Today, 20m, 30m, 83.16m, 0m, null, CustomsPaidTo: "otro"))).StatusCode);
    }
}
