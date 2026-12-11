using System.Net;
using System.Net.Http.Json;
using System.Text;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class DetractionTests() : InvoicingTestBase("detraction")
{
    private const string Bn = "00-123-456789";

    private Task<HttpResponseMessage> SaveIssuer(string? account) =>
        Admin.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto(Ruc, "EMPRESA DE PRUEBA SAC", "PRUEBA", "Av. Principal 123", account));

    private Task<HttpResponseMessage> Detracted(Guid order, string series = "F001", string code = "037") =>
        Admin.PostAsJsonAsync($"/api/sales/orders/{order}/invoice", new InvoiceRequest(series, D, null, code));

    [RequiresPostgresFact]
    public async Task Factura_con_detraccion_la_declara_en_el_XML_y_controla_el_deposito()
    {
        await Prepare();
        var order = await ConfirmedOrder(10);                                                          // 1000 + IGV = 1180
        Assert.Equal(HttpStatusCode.Conflict, (await Detracted(order)).StatusCode);                    // falta la cuenta del Banco de la Nación
        Assert.Equal(HttpStatusCode.OK, (await SaveIssuer(Bn)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Detracted(order, code: "999")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Detracted(await ConfirmedOrder(5))).StatusCode);  // 590: bajo el mínimo

        var res = await Detracted(order);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var inv = (await res.Content.ReadFromJsonAsync<InvoiceDto>())!;
        Assert.True(inv.Electronic!.Status == "accepted", $"{inv.Electronic.Status} {inv.Electronic.ResponseCode} {inv.Electronic.ResponseDescription} {inv.Electronic.LastError}");
        Assert.Equal(("037", 142m), (inv.DetractionCode, inv.DetractionAmount));                       // 12 % de 1180 en soles enteros

        var xml = Encoding.UTF8.GetString(await Admin.GetByteArrayAsync($"/api/einvoicing/documents/{inv.Electronic!.DocumentId}/xml"));
        Assert.Contains("listID=\"1001\"", xml);
        Assert.Contains("languageLocaleID=\"2006\"", xml);
        Assert.Contains(Bn, xml);
        Assert.Contains(">1038.00</cbc:Amount>", xml);                                                 // neto pendiente de pago

        var item = (await Admin.Open()).Single(i => i.Number == inv.Number);
        Assert.Equal(142m, item.DetractionPending);
        var account = await Admin.CashAccount();
        Task<HttpResponseMessage> Deposit(decimal amount, string? reference) =>
            Admin.PostAsJsonAsync("/api/treasury/payments", new PaymentRequest(D, account.Id, "detraction", reference, [new PaymentLineInput(item.Id, amount)]));
        // Los fondos de detracciones no comparten cuenta contable con otra caja o banco activos (revisión contable A4).
        var shared = await Admin.CashAccount("OPER");
        var mixed = await Deposit(142m, "123456");
        Assert.Equal(HttpStatusCode.Conflict, mixed.StatusCode);
        Assert.Contains("cuenta contable propia", await mixed.Content.ReadAsStringAsync());
        await Admin.PutAsJsonAsync($"/api/treasury/accounts/{shared.Id}", new SaveCashAccountRequest("OPER", "Cuenta OPER", "bank", "1041", "Banco", "191-000", false));   // se desactiva
        Assert.Equal(HttpStatusCode.BadRequest, (await Deposit(142m, null)).StatusCode);               // sin constancia
        Assert.Equal(HttpStatusCode.Conflict, (await Deposit(200m, "123456")).StatusCode);
        var ok = await Deposit(142m, "123456");
        Assert.True(ok.StatusCode == HttpStatusCode.Created, await ok.Content.ReadAsStringAsync());
        var after = (await Admin.Open()).Single(i => i.Number == inv.Number);
        Assert.Equal((0m, 1038m), (after.DetractionPending, after.Balance));
    }

    [RequiresPostgresFact]
    public async Task Gasto_con_factura_registra_la_detraccion_por_depositar()
    {
        await Prepare();
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/purchasing/setup/apply-defaults", null)).StatusCode);
        var supplier = await Admin.PostAsJsonAsync("/api/masterdata/partners", new NovaERP.Modules.MasterData.Contracts.SavePartnerRequest(false, true, "6", "20131312955", "Proveedor SAC", null, null, null, null, 30, 0m, "PEN", true, null));
        var id = (await supplier.Content.ReadFromJsonAsync<NovaERP.Modules.MasterData.Contracts.PartnerDto>())!.Id;
        var res = await Admin.PostAsJsonAsync("/api/purchasing/expenses", new ExpenseRequest(id, "01", "F001", "77", D, null, null, "636", "Consultoría", 1000m, true, null, false, "022"));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var payable = (await Admin.GetFromJsonAsync<OpenItemDto[]>("/api/treasury/open-items?kind=payable"))!.Single();
        Assert.Equal(142m, payable.DetractionPending);
    }

    private async Task<InvoiceDto> Accepted(Guid order, InvoiceRequest request)
    {
        var res = await Admin.PostAsJsonAsync($"/api/sales/orders/{order}/invoice", request);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var inv = (await res.Content.ReadFromJsonAsync<InvoiceDto>())!;
        Assert.True(inv.Electronic!.Status == "accepted", $"{inv.Electronic.Status} {inv.Electronic.ResponseCode} {inv.Electronic.ResponseDescription} {inv.Electronic.LastError}");
        return inv;
    }

    private async Task<string> Xml(InvoiceDto inv) =>
        Encoding.UTF8.GetString(await Admin.GetByteArrayAsync($"/api/einvoicing/documents/{inv.Electronic!.DocumentId}/xml"));

    [RequiresPostgresFact]
    public async Task Bienes_recursos_hidrobiologicos_y_transporte_declaran_sus_datos()
    {
        await Prepare();
        Assert.Equal(HttpStatusCode.OK, (await SaveIssuer(Bn)).StatusCode);

        // bien del anexo 2: operación 1001
        var goods = await Accepted(await ConfirmedOrder(10), new InvoiceRequest("F001", D, null, "009"));
        Assert.Equal(118m, goods.DetractionAmount);                                                    // 10 % de 1180
        Assert.Contains("listID=\"1001\"", await Xml(goods));
        // anexo 1: el mínimo es media UIT
        var small = await Admin.PostAsJsonAsync($"/api/sales/orders/{await ConfirmedOrder(10)}/invoice", new InvoiceRequest("F001", D, null, "001"));
        Assert.Equal(HttpStatusCode.Conflict, small.StatusCode);

        var catchData = new HydrobiologicalData("CE-12345", "Don Pedro", "Anchoveta", 3.5m, "Chimbote", D);
        var order = await ConfirmedOrder(10);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/sales/orders/{order}/invoice", new InvoiceRequest("F001", D, null, "004"))).StatusCode);
        var fishing = await Accepted(order, new InvoiceRequest("F001", D, null, "004", catchData));
        var xml = await Xml(fishing);
        Assert.Contains("listID=\"1002\"", xml);
        Assert.Contains("CE-12345", xml);
        Assert.Contains("unitCode=\"TNE\"", xml);

        var trip = new CargoTransportData("150101", "Av. Argentina 100, Lima", "040101", "Parque Industrial, Arequipa", "Lima - Arequipa, 20 TM", 2000m, 1900m, 2100m);
        var cargo = await Accepted(await ConfirmedOrder(5), new InvoiceRequest("F001", D, null, "027", Cargo: trip));
        Assert.Equal(80m, cargo.DetractionAmount);                                                     // 4 % del valor referencial, mayor que 590
        xml = await Xml(cargo);
        Assert.Contains("listID=\"1004\"", xml);
        Assert.Contains(">150101</cbc:ID>", xml);
        Assert.Contains("catalogo54", xml);
    }
}

