using System.Net;
using System.Net.Http.Json;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.OseEmulator;

namespace NovaERP.Platform.IntegrationTests;

public class NotesTests() : InvoicingTestBase("note")
{
    private Task<HttpResponseMessage> Credit(Guid invoice, string reason, string series = "F001", params NoteLineInput[] lines) =>
        Admin.PostAsJsonAsync($"/api/sales/invoices/{invoice}/credit-notes", new NoteRequest(series, reason, "Sustento de prueba", D, lines.Length == 0 ? null : lines));
    private Task<HttpResponseMessage> Debit(Guid invoice, string reason, string series = "F001", params NoteLineInput[] lines) =>
        Admin.PostAsJsonAsync($"/api/sales/invoices/{invoice}/debit-notes", new NoteRequest(series, reason, "Sustento de prueba", D, lines));

    private static async Task<NoteDto> Created(Task<HttpResponseMessage> request)
    {
        var res = await request;
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<NoteDto>())!;
    }

    private static NoteLineInput Back(decimal qty, int line = 1) => new(line, qty, null, null, null);
    private static NoteLineInput Off(decimal amount, int line = 1) => new(line, null, amount, null, null);
    private static NoteLineInput Charge(decimal amount, string text = "Concepto", string? aff = null) => new(null, null, amount, text, aff);

    private async Task<StockRow> Stock() => (await Admin.GetFromJsonAsync<StockRow[]>($"/api/inventory/stock?itemId={Goods}&warehouseId={Wh}"))!.Single();

    private async Task<JournalEntryDto> Entry(string number)
    {
        var list = (await Admin.GetFromJsonAsync<JournalEntrySummary[]>("/api/accounting/entries"))!;
        var e = (await Admin.GetFromJsonAsync<JournalEntryDto>($"/api/accounting/entries/{list.Single(x => x.Number == number).Id}"))!;
        Assert.Equal(e.TotalDebit, e.TotalCredit);
        return e;
    }

    private static (string, decimal, decimal)[] Lines(JournalEntryDto e) => e.Lines.Select(l => (l.AccountCode, l.Debit, l.Credit)).ToArray();

    [RequiresPostgresFact]
    public async Task Nota_de_credito_por_anulacion_revierte_ingresos_IGV_y_devuelve_el_stock_a_su_costo()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(2));
        Assert.Equal(48m, (await Stock()).Quantity);

        var note = await Created(Credit(inv.Id, "01"));
        Assert.Equal(("07", "F001-00000001", inv.Number, 200m, 36m, 236m), (note.DocTypeCode, note.Number, note.InvoiceNumber, note.Taxable, note.Igv, note.Total));
        Assert.Equal("accepted", note.Electronic!.Status);
        var stock = await Stock();
        Assert.Equal((50m, 3000m), (stock.Quantity, stock.Value));              // vuelve al costo con el que salió (60)
        var e = await Entry(note.JournalNumber);
        Assert.Equal(new[] { ("70121", 200m, 0m), ("40111", 36m, 0m), ("1212", 0m, 236m), ("20111", 120m, 0m), ("69121", 0m, 120m) }, Lines(e));

        var xml = await Admin.GetStringAsync($"/api/einvoicing/documents/{note.Electronic.DocumentId}/xml");
        Assert.Contains("CreditNote", xml); Assert.Contains($"<cbc:ReferenceID>{inv.Number}</cbc:ReferenceID>", xml); Assert.Contains("<cbc:ResponseCode>01</cbc:ResponseCode>", xml);

        var detail = (await Admin.GetFromJsonAsync<InvoiceDto>($"/api/sales/invoices/{inv.Id}"))!;
        Assert.Equal(note.Number, detail.Notes!.Single().Number);
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(inv.Id, "06")).StatusCode);            // ya no queda saldo
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(inv.Id, "07", "F001", Back(1))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Devoluciones_parciales_no_superan_lo_facturado_y_la_ultima_cierra_el_saldo()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(3));                           // 300 + 54 = 354
        var a = await Created(Credit(inv.Id, "07", "F001", Back(1)));
        Assert.Equal((100m, 18m, 118m), (a.Taxable, a.Igv, a.Total));
        Assert.Equal(48m, (await Stock()).Quantity);
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(inv.Id, "07", "F001", Back(3))).StatusCode);     // quedan 2
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(inv.Id, "01")).StatusCode);                       // ya tiene notas
        var b = await Created(Credit(inv.Id, "07", "F001", Back(2)));
        Assert.Equal((200m, 36m, "F001-00000002"), (b.Taxable, b.Igv, b.Number));
        Assert.Equal(inv.Total, a.Total + b.Total);
        Assert.Equal((50m, 3000m), ((await Stock()).Quantity, (await Stock()).Value));
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(inv.Id, "09", "F001", Off(1))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Rebaja_de_precio_no_mueve_stock()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(2));
        var note = await Created(Credit(inv.Id, "09", "F001", Off(50)));
        Assert.Equal((50m, 9m, 59m), (note.Taxable, note.Igv, note.Total));
        Assert.Null(note.InventoryNumber); Assert.Equal(48m, (await Stock()).Quantity);
        Assert.Equal(new[] { ("741", 50m, 0m), ("40111", 9m, 0m), ("1212", 0m, 59m) }, Lines(await Entry(note.JournalNumber)));      // un descuento posterior va a 741
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(inv.Id, "09", "F001", Off(150.01m))).StatusCode);     // quedan 150
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(inv.Id, "09", "F001", Off(10, line: 9))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Notas_de_debito_por_interes_aumento_y_penalidad()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());

        var interest = await Created(Debit(inv.Id, "01", "F001", Charge(10, "Interés por mora")));
        Assert.Equal(("08", 10m, 1.8m, 11.8m), (interest.DocTypeCode, interest.Taxable, interest.Igv, interest.Total));
        Assert.Equal("accepted", interest.Electronic!.Status);
        Assert.Equal(new[] { ("1212", 11.8m, 0m), ("772", 0m, 10m), ("40111", 0m, 1.8m) }, Lines(await Entry(interest.JournalNumber)));

        var penalty = await Created(Debit(inv.Id, "03", "F001", Charge(25, "Penalidad")));
        Assert.Equal((25m, 0m, 25m, "F001-00000002"), (penalty.Unaffected, penalty.Igv, penalty.Total, penalty.Number));
        Assert.Equal("accepted", penalty.Electronic!.Status);
        Assert.Equal(new[] { ("1212", 25m, 0m), ("75", 0m, 25m) }, Lines(await Entry(penalty.JournalNumber)));
        Assert.Equal(HttpStatusCode.Conflict, (await Debit(inv.Id, "03", "F001", Charge(25, "Penalidad", "taxed"))).StatusCode);

        var increase = await Created(Debit(inv.Id, "02", "F001", Charge(30, "Ajuste de precio")));
        Assert.Equal("accepted", increase.Electronic!.Status);
        Assert.Contains("DebitedQuantity", await Admin.GetStringAsync($"/api/einvoicing/documents/{increase.Electronic.DocumentId}/xml"));
    }

    [RequiresPostgresFact]
    public async Task Reglas_de_las_notas()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());
        Assert.Equal(HttpStatusCode.BadRequest, (await Credit(inv.Id, "01", "B001")).StatusCode);            // la factura exige serie F
        Assert.Equal(HttpStatusCode.BadRequest, (await Credit(inv.Id, "08")).StatusCode);                    // motivo no soportado
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/credit-notes", new NoteRequest("F001", "01", " ", D, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/credit-notes", new NoteRequest("F001", "01", "x", D.AddDays(-1), null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Credit(Guid.NewGuid(), "01")).StatusCode);

        Ose.InjectNext(new Fault.Unavailable());
        var unsent = await Issue(await ConfirmedOrder());
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(unsent.Id, "01")).StatusCode);                    // aún no aceptada
        Assert.Empty((await Admin.GetFromJsonAsync<InvoiceDto>($"/api/sales/invoices/{unsent.Id}"))!.Notes!);
    }

    [RequiresPostgresFact]
    public async Task Nota_sobre_boleta_se_informa_en_el_resumen_diario()
    {
        await Prepare(docType: "1", docNumber: "12345678");
        var boleta = await Issue(await ConfirmedOrder(2), "B001");
        Assert.Equal(HttpStatusCode.Conflict, (await Credit(boleta.Id, "06", "B001")).StatusCode);             // primero hay que informarla
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsJsonAsync("/api/einvoicing/summaries", new CreateSummaryRequest(D))).StatusCode);

        var note = await Created(Credit(boleta.Id, "07", "B001", Back(1)));
        Assert.Equal(("pending", "B001-00000001"), (note.Electronic!.Status, note.Number));
        var res = await Admin.PostAsJsonAsync("/api/einvoicing/summaries", new CreateSummaryRequest(D));
        var batch = (await res.Content.ReadFromJsonAsync<BatchInfo[]>())!.Single();
        Assert.Equal(("accepted", 1), (batch.Status, batch.Documents));
        var xml = await Admin.GetStringAsync($"/api/einvoicing/batches/{batch.Id}/xml");
        Assert.Contains("BillingReference", xml); Assert.Contains($">{boleta.Number}<", xml); Assert.Contains(">07<", xml);
    }

    [RequiresPostgresFact]
    public async Task Las_notas_no_se_modifican_y_exigen_permiso()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());
        var note = await Created(Credit(inv.Id, "01"));
        await using var conn = new NpgsqlConnection(TenantConn); await conn.OpenAsync();
        foreach (var sql in new[] { "update sales.notes set total = 1", "delete from sales.note_lines", "delete from sales.notes", "truncate sales.notes cascade" })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        }
        Assert.Equal(note.Total, (await Admin.GetFromJsonAsync<NoteDto>($"/api/sales/notes/{note.Id}"))!.Total);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync($"/api/sales/notes/{note.Id}")).StatusCode);
    }
}
