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
        Assert.Equal((120m, 36m - 14.40m, -(236m - 94.40m)), (await Balance("6011"), await Balance("40111"), await Balance("4212")));
        Assert.Equal(await Balance("20111"), -(await Balance("6111")));
        Assert.Equal(HttpStatusCode.BadRequest, (await Note(inv.Id, "return", "2", quantity: 7m)).StatusCode);   // quedan 6
        Assert.Equal(HttpStatusCode.Conflict, (await Note(inv.Id, "discount", "1", amount: 10m)).StatusCode);     // mismo número
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/purchasing/invoices/{inv.Id}/reverse", new ReversePurchaseRequest("Anular"))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Undo(note.Id)).StatusCode);
        Assert.Equal(10m, (await Stock())!.Quantity);
        Assert.Equal(236m, await Owed(inv.Id));
        Assert.Equal(HttpStatusCode.Conflict, (await Undo(note.Id)).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Devolucion_con_diferencia_de_costo_deja_60_y_61_en_cero_y_la_diferencia_al_costo_de_ventas()
    {
        var inv = await Billed();                                                                  // 10 a 20, costo promedio 20
        Assert.Equal(HttpStatusCode.Created, (await Note(inv.Id, "discount", "1", amount: 20m)).StatusCode);   // el stock baja a 180 (promedio 18)
        Assert.Equal(HttpStatusCode.Created, (await Note(inv.Id, "return", "2", quantity: 4m)).StatusCode);    // se devuelven 4 al precio de la factura (80) con costo 72
        Assert.Equal((100m, -100m), (await Balance("6011"), await Balance("6111")));                // compras y variación de existencias netean
        Assert.Equal((108m, -8m), (await Balance("20111"), await Balance("69121")));                // la diferencia de 8 va al costo de ventas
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
        Assert.Equal((180m, -10m), (await Balance("6011"), await Balance("69121")));
        Assert.Equal(236m - discount.Total, await Owed(inv.Id));

        var increase = await Read<SupplierNoteDto>(await Note(inv.Id, "price_increase", "11", amount: 40m));
        Assert.Equal("08", increase.DocTypeCode);
        Assert.Equal(110m, (await Stock())!.Value);
        Assert.Equal((220m, 10m), (await Balance("6011"), await Balance("69121")));
        Assert.Equal(236m - discount.Total + increase.Total, await Owed(inv.Id));
    }
}

public class ExpenseTests() : PurchasingTestBase("expense")
{
    private int _n;
    private Task<HttpResponseMessage> Expense(string docType, decimal amount, bool suspended = false, string account = "632") =>
        Admin.PostAsJsonAsync("/api/purchasing/expenses", new ExpenseRequest(Supplier, docType, "E001", (++_n).ToString(), Today, null, null, account, "Servicio de prueba", amount, true, null, suspended));

    private async Task<OpenItemDto> Item(Guid source) =>
        (await Admin.GetFromJsonAsync<OpenItemDto[]>("/api/treasury/open-items?kind=payable&all=true"))!.Single(i => i.SourceId == source);

    [RequiresPostgresFact]
    public async Task Solo_la_factura_da_credito_fiscal_y_la_boleta_va_integra_al_gasto()
    {
        await Prepare();
        var invoice = await Read<ExpenseDto>(await Expense("01", 100m, account: "636"));
        Assert.Equal((100m, 18m, 118m, 0m), (invoice.Base, invoice.Igv, invoice.Total, invoice.Withholding));
        var ticket = await Read<ExpenseDto>(await Expense("03", 59m));
        Assert.Equal((59m, 0m, 59m), (ticket.Base, ticket.Igv, ticket.Total));
        Assert.Equal((100m, 59m, 18m, -177m), (await Balance("636"), await Balance("632"), await Balance("40111"), await Balance("4212")));
        Assert.Equal(HttpStatusCode.BadRequest, (await Expense("01", 10m, account: "4212")).StatusCode);

        var undo = await Admin.PostAsJsonAsync($"/api/purchasing/expenses/{ticket.Id}/reverse", new ReversePurchaseRequest("Duplicada"));
        Assert.Equal(HttpStatusCode.OK, undo.StatusCode);
        Assert.Equal(0m, await Balance("632"));
    }

    [RequiresPostgresFact]
    public async Task Recibo_por_honorarios_retiene_al_pagar_y_los_parciales_suman_exacto()
    {
        await Prepare();
        var small = await Read<ExpenseDto>(await Expense("02", 1500m));
        Assert.Equal(0m, small.Withholding);                                                   // no supera el mínimo
        Assert.Equal(0m, (await Read<ExpenseDto>(await Expense("02", 3000m, suspended: true))).Withholding);
        var fee = await Read<ExpenseDto>(await Expense("02", 2000.05m));
        Assert.Equal(160m, fee.Withholding);

        var account = await Admin.CashAccount();
        var item = await Item(fee.Id);
        var first = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 1000.03m));
        var second = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 1000.02m));
        Assert.Equal(2000.05m - 160m, first.Amount + second.Amount);                           // sale el neto
        Assert.Equal(-160m, await Balance("40172"));
        Assert.Equal(0m, (await Item(fee.Id)).Balance);
        Assert.Equal(HttpStatusCode.OK, (await Admin.Reverse(second.Id)).StatusCode);
        Assert.Equal(1000.02m, (await Item(fee.Id)).Balance);
    }

    [RequiresPostgresFact]
    public async Task Pago_en_efectivo_sobre_el_umbral_exige_confirmacion()
    {
        await Prepare();
        var big = await Read<ExpenseDto>(await Expense("01", 2000m));
        var account = await Admin.CashAccount("CAJA", "101");
        var item = await Item(big.Id);
        Task<HttpResponseMessage> Cash(bool accept) => Admin.PostAsJsonAsync("/api/treasury/payments",
            new PaymentRequest(null, account.Id, "cash", null, [new PaymentLineInput(item.Id, 100m)], accept));
        Assert.Equal(HttpStatusCode.Conflict, (await Cash(false)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Cash(true)).StatusCode);
    }
}
