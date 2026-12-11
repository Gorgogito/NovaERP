using System.Net;
using System.Net.Http.Json;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Purchasing;
using NovaERP.Modules.Purchasing.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class PurchaseAmountsTests
{
    [Fact]
    public void Los_parciales_suman_exactamente_el_importe_de_la_linea()
    {
        decimal net = 100m, qty = 3m, done = 0, amount = 0;
        var parts = new List<decimal>();
        for (var i = 0; i < 3; i++) { var p = PurchaseAmounts.Partial(net, qty, done, amount, 1); parts.Add(p); done += 1; amount += p; }
        Assert.Equal(new[] { 33.33m, 33.34m, 33.33m }, parts);
        Assert.Equal(net, parts.Sum());
    }
}

public abstract class PurchasingTestBase(string slug) : TenantApiTestBase(slug)
{
    protected Guid Supplier, Goods, Service, Wh;
    protected static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));

    protected async Task Prepare()
    {
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/accounting/accounts/load-template", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/purchasing/setup/apply-defaults", null)).StatusCode);
        var p = await Admin.PostAsJsonAsync("/api/masterdata/partners", new SavePartnerRequest(false, true, "6", "20100070970", "Proveedor SAC", null, null, null, null, 15, 0m, "PEN", true, null));
        Assert.Equal(HttpStatusCode.Created, p.StatusCode);
        Supplier = (await p.Content.ReadFromJsonAsync<PartnerDto>())!.Id;
        async Task<Guid> Item(string code, string kind) => (await (await Admin.PostAsJsonAsync("/api/masterdata/items", new SaveItemRequest(code, code, kind, "NIU", true, true, "taxed", 100m, "PEN", true, null))).Content.ReadFromJsonAsync<ItemDto>())!.Id;
        Goods = await Item("MERC-1", "inventory");
        Service = await Item("SERV-1", "service");
        Wh = (await (await Admin.PostAsJsonAsync("/api/inventory/warehouses", new SaveWarehouseRequest("ALM1", "Almacén 1", true))).Content.ReadFromJsonAsync<WarehouseDto>())!.Id;
    }

    protected async Task<PurchaseOrderDto> Order(params PurchaseLineInput[] lines)
    {
        var res = await Admin.PostAsJsonAsync("/api/purchasing/orders", new SavePurchaseOrderRequest(Supplier, Today, null, null, lines));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<PurchaseOrderDto>())!;
    }

    protected async Task<PurchaseOrderDto> Confirmed(params PurchaseLineInput[] lines)
    {
        var o = await Order(lines);
        var res = await Admin.PostAsync($"/api/purchasing/orders/{o.Id}/confirm", null);
        return (await res.Content.ReadFromJsonAsync<PurchaseOrderDto>())!;
    }

    protected Task<HttpResponseMessage> Receive(Guid order, params QuantityInput[] lines) =>
        Admin.PostAsJsonAsync($"/api/purchasing/orders/{order}/receipts", new ReceiptRequest(null, "GR-1", lines.Length == 0 ? null : lines));

    protected Task<HttpResponseMessage> Bill(Guid order, string number = "123", decimal? igv = null, params QuantityInput[] lines) =>
        Admin.PostAsJsonAsync($"/api/purchasing/orders/{order}/invoices", new PurchaseInvoiceRequest("01", "F001", number, Today, null, null, igv, lines.Length == 0 ? null : lines));

    protected async Task<T> Read<T>(HttpResponseMessage res)
    {
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<T>())!;
    }

    protected Task<PurchaseOrderDto> Get(Guid id) => Admin.GetFromJsonAsync<PurchaseOrderDto>($"/api/purchasing/orders/{id}")!;
    protected async Task<StockRow?> Stock() => (await Admin.GetFromJsonAsync<StockRow[]>($"/api/inventory/stock?itemId={Goods}&warehouseId={Wh}"))!.SingleOrDefault();

    /// <summary>Saldo (debe − haber) de una cuenta según el balance de comprobación.</summary>
    protected async Task<decimal> Balance(string account)
    {
        var tb = (await Admin.GetFromJsonAsync<TrialBalanceDto>($"/api/accounting/reports/trial-balance?from={Today.Year}-01-01&to={Today.Year}-12-31"))!;
        var row = tb.Rows.SingleOrDefault(r => r.AccountCode == account);
        return row is null ? 0 : row.Debit - row.Credit;
    }

    protected async Task<decimal> OpenAmount(Guid source)
    {
        await using var c = new NpgsqlConnection(TenantConn); await c.OpenAsync();
        await using var cmd = new NpgsqlCommand("select coalesce(sum(amount), 0) from treasury.open_items where source_id = @s and kind = 'payable' and cancelled_at is null", c);
        cmd.Parameters.AddWithValue("s", source);
        return (decimal)(await cmd.ExecuteScalarAsync())!;
    }
}

public class PurchasingTests() : PurchasingTestBase("purch")
{
    [RequiresPostgresFact]
    public async Task Orden_recepcion_y_factura_dejan_stock_asientos_y_cuenta_por_pagar()
    {
        await Prepare();
        var order = await Confirmed(new PurchaseLineInput(Goods, Wh, 10, 60m, 0), new PurchaseLineInput(Service, null, 1, 50m, 0));
        Assert.Equal(("OC-00000001", "confirmed", 650m, 117m, 767m), (order.Number, order.Status, order.Taxable, order.Igv, order.Total));

        var received = await Read<PurchaseOrderDto>(await Receive(order.Id));
        Assert.Equal("confirmed", received.Status);                                   // falta la factura
        Assert.Equal((10m, 600m), ((await Stock())!.Quantity, (await Stock())!.Value));
        Assert.Equal((600m, -600m, 600m, -600m), (await Balance("6011"), await Balance("4211"), await Balance("20111"), await Balance("6111")));

        var invoice = await Read<PurchaseInvoiceDto>(await Bill(order.Id));
        Assert.Equal(("F001-123", 767m, 117m, Today.AddDays(15)), (invoice.Number, invoice.Total, invoice.Igv, invoice.DueDate));
        Assert.Equal((0m, 50m, 117m, -767m), (await Balance("4211"), await Balance("639"), await Balance("40111"), await Balance("4212")));
        Assert.Equal(767m, await OpenAmount(invoice.Id));
        Assert.Equal("closed", (await Get(order.Id)).Status);
    }

    [RequiresPostgresFact]
    public async Task Recepciones_y_facturas_parciales_saldan_la_cuenta_por_facturar_al_centimo()
    {
        await Prepare();
        var order = await Confirmed(new PurchaseLineInput(Goods, Wh, 3, 33.3333m, 0));        // importe de línea 100.00
        await Read<PurchaseOrderDto>(await Receive(order.Id, new QuantityInput(1, 1)));
        var first = await Read<PurchaseInvoiceDto>(await Bill(order.Id, "1"));
        Assert.Equal(33.33m, first.Taxable);
        Assert.Equal(HttpStatusCode.Conflict, (await Bill(order.Id, "2")).StatusCode);        // nada recibido sin facturar
        await Read<PurchaseOrderDto>(await Receive(order.Id, new QuantityInput(1, 1)));
        await Read<PurchaseOrderDto>(await Receive(order.Id));
        Assert.Equal(HttpStatusCode.Conflict, (await Receive(order.Id)).StatusCode);          // ya llegó todo
        var rest = await Read<PurchaseInvoiceDto>(await Bill(order.Id, "2"));
        Assert.Equal(66.67m, rest.Taxable);
        Assert.Equal(0m, await Balance("4211"));
        Assert.Equal("closed", (await Get(order.Id)).Status);
    }

    [RequiresPostgresFact]
    public async Task Validaciones_de_la_factura_del_proveedor()
    {
        await Prepare();
        var a = await Confirmed(new PurchaseLineInput(Service, null, 1, 100m, 0));
        Assert.Equal(HttpStatusCode.BadRequest, (await Bill(a.Id, "0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Bill(a.Id, "5", igv: 25m)).StatusCode);       // IGV que no corresponde
        var ok = await Read<PurchaseInvoiceDto>(await Bill(a.Id, "5", igv: 18.01m));                 // diferencia de redondeo
        Assert.Equal((18.01m, 118.01m), (ok.Igv, ok.Total));
        var b = await Confirmed(new PurchaseLineInput(Service, null, 1, 100m, 0));
        Assert.Equal(HttpStatusCode.Conflict, (await Bill(b.Id, "005")).StatusCode);                 // mismo comprobante del proveedor
        Assert.Equal(HttpStatusCode.Created, (await Bill(b.Id, "6")).StatusCode);

        // una orden en borrador no se recibe ni se factura; sin cliente-proveedor no hay orden
        var draft = await Order(new PurchaseLineInput(Goods, Wh, 1, 10m, 0));
        Assert.Equal(HttpStatusCode.Conflict, (await Receive(draft.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Bill(draft.Id, "7")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/purchasing/orders", new SavePurchaseOrderRequest(Guid.NewGuid(), Today, null, null, [new(Goods, Wh, 1, 10m, 0)]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/purchasing/orders", new SavePurchaseOrderRequest(Supplier, Today, null, null, [new(Goods, null, 1, 10m, 0)]))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Reversas_en_orden_dejan_todo_en_cero()
    {
        await Prepare();
        var order = await Confirmed(new PurchaseLineInput(Goods, Wh, 5, 20m, 0));
        var receipt = (await Read<PurchaseOrderDto>(await Receive(order.Id))).Receipts.Single();
        var invoice = await Read<PurchaseInvoiceDto>(await Bill(order.Id));

        Task<HttpResponseMessage> ReverseReceipt() => Admin.PostAsJsonAsync($"/api/purchasing/receipts/{receipt.Id}/reverse", new ReversePurchaseRequest("Error de registro"));
        Task<HttpResponseMessage> ReverseInvoice() => Admin.PostAsJsonAsync($"/api/purchasing/invoices/{invoice.Id}/reverse", new ReversePurchaseRequest("Error de registro"));

        Assert.Equal(HttpStatusCode.Conflict, (await ReverseReceipt()).StatusCode);              // facturada
        Assert.True((await Read<PurchaseInvoiceDto>(await ReverseInvoice())).IsReversed);
        Assert.Equal(HttpStatusCode.Conflict, (await ReverseInvoice()).StatusCode);
        Assert.Equal(("confirmed", 0m), ((await Get(order.Id)).Status, await OpenAmount(invoice.Id)));
        await Read<PurchaseOrderDto>(await ReverseReceipt());
        Assert.Equal(0m, (await Stock())?.Quantity ?? 0m);                             // sin existencias no hay fila
        foreach (var account in new[] { "6011", "6111", "20111", "40111", "4211", "4212" }) Assert.Equal(0m, await Balance(account));
        // anulado el registro, el mismo comprobante puede volver a ingresarse
        await Read<PurchaseOrderDto>(await Receive(order.Id));
        Assert.Equal(HttpStatusCode.Created, (await Bill(order.Id)).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Cancelar_cerrar_e_inmutabilidad()
    {
        await Prepare();
        var a = await Confirmed(new PurchaseLineInput(Goods, Wh, 4, 10m, 0));
        Assert.Equal("cancelled", (await Read<PurchaseOrderDto>(await Admin.PostAsync($"/api/purchasing/orders/{a.Id}/cancel", null))).Status);

        var b = await Confirmed(new PurchaseLineInput(Goods, Wh, 4, 10m, 0));
        await Read<PurchaseOrderDto>(await Receive(b.Id, new QuantityInput(1, 1)));
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsync($"/api/purchasing/orders/{b.Id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsync($"/api/purchasing/orders/{b.Id}/close", null)).StatusCode);   // recibido sin facturar
        await Read<PurchaseInvoiceDto>(await Bill(b.Id));
        Assert.Equal("closed", (await Read<PurchaseOrderDto>(await Admin.PostAsync($"/api/purchasing/orders/{b.Id}/close", null))).Status);

        await using var c = new NpgsqlConnection(TenantConn); await c.OpenAsync();
        foreach (var sql in new[] { "update purchasing.invoices set total = 1, taxable = 1, igv = 0", "delete from purchasing.receipt_lines", "delete from purchasing.receipts" })
        {
            await using var cmd = new NpgsqlCommand(sql, c);
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        }
    }
}
