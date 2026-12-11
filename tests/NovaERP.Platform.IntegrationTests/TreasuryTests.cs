using System.Net;
using System.Net.Http.Json;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.Modules.Treasury.Contracts;
using NovaERP.OseEmulator;

namespace NovaERP.Platform.IntegrationTests;

internal static class TreasuryApi
{
    public static async Task<CashAccountDto> CashAccount(this HttpClient http, string code = "BCP", string ledger = "1041")
    {
        var res = await http.PostAsJsonAsync("/api/treasury/accounts", new SaveCashAccountRequest(code, "Cuenta " + code, "bank", ledger, "Banco", "191-000", true));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<CashAccountDto>())!;
    }

    public static async Task<OpenItemDto[]> Open(this HttpClient http, string kind = "receivable", bool all = false) =>
        (await http.GetFromJsonAsync<OpenItemDto[]>($"/api/treasury/open-items?kind={kind}&all={all}"))!;

    public static Task<HttpResponseMessage> Pay(this HttpClient http, Guid account, params PaymentLineInput[] lines) =>
        http.PostAsJsonAsync("/api/treasury/payments", new PaymentRequest(null, account, "transfer", "OP-1", lines));

    public static async Task<PaymentDto> Paid(this HttpClient http, Guid account, params PaymentLineInput[] lines)
    {
        var res = await http.Pay(account, lines);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<PaymentDto>())!;
    }

    public static Task<HttpResponseMessage> Reverse(this HttpClient http, Guid payment) =>
        http.PostAsJsonAsync($"/api/treasury/payments/{payment}/reverse", new ReversePaymentRequest("Error de registro"));
}

public class CollectionTests() : InvoicingTestBase("cobr")
{
    private Task<JournalEntrySummary[]> Entries() => Admin.GetFromJsonAsync<JournalEntrySummary[]>("/api/accounting/entries")!;

    [RequiresPostgresFact]
    public async Task Cobro_parcial_y_total_con_asiento_saldos_y_reversa()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(2));                       // total 236
        var bank = await Admin.CashAccount();
        var item = Assert.Single(await Admin.Open());
        Assert.Equal((inv.Number, 236m, 236m, inv.DueDate), (item.Number, item.Amount, item.Balance, item.DueDate));

        var first = await Admin.Paid(bank.Id, new PaymentLineInput(item.Id, 100m));
        Assert.Equal(("CB-00000001", "in", 100m), (first.Number, first.Flow, first.Amount));
        Assert.Equal(136m, Assert.Single(await Admin.Open()).Balance);
        var entry = (await Admin.GetFromJsonAsync<JournalEntryDto>($"/api/accounting/entries/{(await Entries()).Single(e => e.Number == first.JournalNumber).Id}"))!;
        Assert.Equal(new[] { ("1041", 100m, 0m), ("1212", 0m, 100m) }, entry.Lines.Select(l => (l.AccountCode, l.Debit, l.Credit)));

        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(bank.Id, new PaymentLineInput(item.Id, 137m))).StatusCode);   // excede el saldo
        var second = await Admin.Paid(bank.Id, new PaymentLineInput(item.Id, 136m));
        Assert.Empty(await Admin.Open());
        Assert.Equal(0m, Assert.Single(await Admin.Open(all: true)).Balance);

        Assert.Equal(HttpStatusCode.OK, (await Admin.Reverse(second.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Reverse(second.Id)).StatusCode);
        Assert.Equal(136m, Assert.Single(await Admin.Open()).Balance);
        var movements = (await Admin.GetFromJsonAsync<AccountMovementsDto>($"/api/treasury/accounts/{bank.Id}/movements"))!;
        Assert.Equal((100m, 1), (movements.Closing, movements.Rows.Count));
    }

    [RequiresPostgresFact]
    public async Task Cobros_bloquean_la_anulacion_y_la_baja_en_curso_bloquea_los_cobros()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());
        var bank = await Admin.CashAccount();
        var item = Assert.Single(await Admin.Open());
        var paid = await Admin.Paid(bank.Id, new PaymentLineInput(item.Id, 18m));
        Task<HttpResponseMessage> Void() => Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/void", new VoidRequest("Error en la operación"));
        Assert.Equal(HttpStatusCode.Conflict, (await Void()).StatusCode);
        await Admin.Reverse(paid.Id);

        Ose.InjectNext(new Fault.Unavailable());
        var batch = (await (await Void()).Content.ReadFromJsonAsync<BatchInfo>())!;
        Assert.Equal("send_error", batch.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(bank.Id, new PaymentLineInput(item.Id, 10m))).StatusCode);
        await Admin.PostAsync($"/api/einvoicing/batches/{batch.Id}/process", null);
        Assert.Empty(await Admin.Open(all: true));                                          // la baja anuló la cuenta por cobrar
    }

    [RequiresPostgresFact]
    public async Task Baja_rechazada_libera_el_documento()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());
        var bank = await Admin.CashAccount();
        Ose.InjectNext(new Fault.Reject("EMU-900", "Rechazo de prueba"));
        await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/void", new VoidRequest("Error en la operación"));
        var item = Assert.Single(await Admin.Open());
        Assert.False(item.OnHold);
        await Admin.Paid(bank.Id, new PaymentLineInput(item.Id, 118m));
    }

    [RequiresPostgresFact]
    public async Task Notas_ajustan_el_saldo_y_el_saldo_a_favor_se_devuelve()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(2));                       // 236
        var bank = await Admin.CashAccount();
        await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/debit-notes", new NoteRequest("F001", "01", "Mora", D, [new NoteLineInput(null, null, 10m, "Interés", null)]));
        Assert.Equal(247.8m, Assert.Single(await Admin.Open()).Balance);

        var item = Assert.Single(await Admin.Open());
        await Admin.Paid(bank.Id, new PaymentLineInput(item.Id, 247.8m));
        var res = await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/credit-notes", new NoteRequest("F001", "07", "Devuelve una", D, [new NoteLineInput(1, 1m, null, null, null)]));
        var credit = (await res.Content.ReadFromJsonAsync<NoteDto>())!;
        var owed = Assert.Single(await Admin.Open());
        Assert.Equal(-credit.Total, owed.Balance);                                           // saldo a favor del cliente

        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(bank.Id, new PaymentLineInput(owed.Id, 10m))).StatusCode);
        var refund = await Admin.Paid(bank.Id, new PaymentLineInput(owed.Id, owed.Balance));
        Assert.Equal(("out", credit.Total), (refund.Flow, refund.Amount));
        Assert.Empty(await Admin.Open());

        var aging = (await Admin.GetFromJsonAsync<AgingRow[]>("/api/treasury/aging?kind=receivable"))!;
        Assert.Empty(aging);
    }
}

public class SupplierPaymentTests() : PurchasingTestBase("pagos")
{
    [RequiresPostgresFact]
    public async Task Pago_de_varias_facturas_conciliacion_y_restricciones()
    {
        await Prepare();
        async Task<PurchaseInvoiceDto> Invoice(string number, decimal amount)
        {
            var order = await Confirmed(new PurchaseLineInput(Service, null, 1, amount, 0));
            return await Read<PurchaseInvoiceDto>(await Bill(order.Id, number));
        }
        var a = await Invoice("1", 100m);                                         // 118
        var b = await Invoice("2", 200m);                                         // 236
        var bank = await Admin.CashAccount();
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/treasury/accounts", new SaveCashAccountRequest("X", "Mala", "bank", "70121", null, null, true))).StatusCode);

        var items = await Admin.Open("payable");
        Assert.Equal(354m, items.Sum(i => i.Balance));
        var payment = await Admin.Paid(bank.Id, items.Select(i => new PaymentLineInput(i.Id, i.Balance)).ToArray());
        Assert.Equal(("PG-00000001", "out", 354m, 2), (payment.Number, payment.Flow, payment.Amount, payment.Lines.Count));
        Assert.Equal((0m, -354m), (await Balance("4212"), await Balance("1041")));

        // con pagos aplicados no se anula la factura del proveedor
        Task<HttpResponseMessage> ReverseInvoice() => Admin.PostAsJsonAsync($"/api/purchasing/invoices/{a.Id}/reverse", new ReversePurchaseRequest("Error de registro"));
        Assert.Equal(HttpStatusCode.Conflict, (await ReverseInvoice()).StatusCode);

        Task<HttpResponseMessage> Reconcile(DateOnly? date) => Admin.PostAsJsonAsync($"/api/treasury/payments/{payment.Id}/reconcile", new ReconcileRequest(date));
        Assert.Equal(HttpStatusCode.BadRequest, (await Reconcile(Today.AddDays(1))).StatusCode);
        Assert.Equal(Today, (await Read<PaymentDto>(await Reconcile(Today))).ReconciledOn);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Reverse(payment.Id)).StatusCode);      // conciliado
        await Read<PaymentDto>(await Reconcile(null));
        Assert.Equal(HttpStatusCode.OK, (await Admin.Reverse(payment.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ReverseInvoice()).StatusCode);
        Assert.Equal(b.Total, Assert.Single(await Admin.Open("payable")).Balance);

        await using var c = new NpgsqlConnection(TenantConn); await c.OpenAsync();
        foreach (var sql in new[] { "update treasury.payments set amount = 1", "delete from treasury.applications" })
        {
            await using var cmd = new NpgsqlCommand(sql, c);
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        }
    }
}

public class LineDocumentTests() : InvoicingTestBase("linedoc")
{
    [RequiresPostgresFact]
    public async Task Cada_linea_del_asiento_guarda_tercero_y_comprobante_y_el_cobro_no_agrupa()
    {
        await Prepare();
        var first = await Issue(await ConfirmedOrder());
        var second = await Issue(await ConfirmedOrder());
        var account = await Admin.CashAccount();
        var open = await Admin.Open();
        var paid = await Admin.Paid(account.Id, open.Select(i => new PaymentLineInput(i.Id, i.Balance)).ToArray());

        async Task<JournalEntryDto> Entry(string number)
        {
            var id = (await Admin.GetFromJsonAsync<JournalEntrySummary[]>("/api/accounting/entries"))!.Single(e => e.Number == number).Id;
            return (await Admin.GetFromJsonAsync<JournalEntryDto>($"/api/accounting/entries/{id}"))!;
        }
        var sale = await Entry(first.JournalNumber!);
        Assert.All(sale.Lines, l => Assert.Equal(("6", Ruc, "01", "F001", "00000001"), (l.Document!.PartyDocType, l.Document.PartyDocNumber, l.Document.DocType, l.Document.Series, l.Document.Number)));

        var collection = await Entry(paid.JournalNumber);
        Assert.Equal(3, collection.Lines.Count);                                                      // banco + una por comprobante
        Assert.Equal(new[] { "00000001", "00000002" }, collection.Lines.Where(l => l.Document is not null).Select(l => l.Document!.Number!).Order());
        Assert.Equal(second.IssueDate, collection.Lines.Single(l => l.Document?.Number == "00000002").Document!.IssueDate);
    }
}

public class OpeningTests() : InvoicingTestBase("opening")
{
    private async Task<decimal> Balance(string account)
    {
        var tb = (await Admin.GetFromJsonAsync<TrialBalanceDto>("/api/accounting/reports/trial-balance?from=2026-01-01&to=2026-12-31"))!;
        var row = tb.Rows.SingleOrDefault(r => r.AccountCode == account);
        return row is null ? 0 : row.Debit - row.Credit;
    }

    [RequiresPostgresFact]
    public async Task Saldos_iniciales_de_documentos_y_banco_se_cobran_y_se_anulan()
    {
        await Prepare();
        var account = await Admin.CashAccount();
        var doc = new OpeningDocumentRequest(D, "receivable", Customer, "01", "F001-900", D.AddDays(-40), D.AddDays(-10), 250m, "1212", null);
        var res = await Admin.PostAsJsonAsync("/api/treasury/openings/documents", doc);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var opening = (await res.Content.ReadFromJsonAsync<OpeningDto>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/treasury/openings/documents", doc)).StatusCode);       // repetido
        var bank = await Admin.PostAsJsonAsync($"/api/treasury/accounts/{account.Id}/opening", new OpeningBalanceRequest(D, 1000m, null));
        Assert.Equal(HttpStatusCode.Created, bank.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/treasury/accounts/{account.Id}/opening", new OpeningBalanceRequest(D, 5m, null))).StatusCode);

        var item = (await Admin.Open()).Single();
        Assert.Equal((250m, "F001-900"), (item.Balance, item.Number));
        Assert.Equal((250m, 1000m, -1250m), (await Balance("1212"), await Balance("1041"), await Balance("591")));
        Assert.Empty(await Docs());                                                                   // sin comprobante electrónico

        var paid = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 100m));
        var movements = (await Admin.GetFromJsonAsync<AccountMovementsDto>($"/api/treasury/accounts/{account.Id}/movements"))!;
        Assert.Equal((1000m, 1100m), (movements.Opening, movements.Closing));

        Task<HttpResponseMessage> Undo() => Admin.PostAsJsonAsync($"/api/treasury/openings/{opening.Id}/reverse", new ReversePaymentRequest("Mal cargado"));
        Assert.Equal(HttpStatusCode.Conflict, (await Undo()).StatusCode);                              // tiene un cobro
        Assert.Equal(HttpStatusCode.OK, (await Admin.Reverse(paid.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Undo()).StatusCode);
        Assert.Empty(await Admin.Open());
        Assert.Equal(0m, await Balance("1212"));
    }
}
