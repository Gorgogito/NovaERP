using System.Net;
using System.Net.Http.Json;
using System.Text;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class IgvRegimeTests() : InvoicingTestBase("igvregimes")
{
    private const string Client = "20131312955";   // distinto del RUC del emisor de las pruebas
    private async Task<AccountDto[]> Chart() => (await Admin.GetFromJsonAsync<AccountDto[]>("/api/accounting/accounts"))!;

    private async Task<JournalEntryDto> Entry(string number)
    {
        var list = (await Admin.GetFromJsonAsync<JournalEntrySummary[]>("/api/accounting/entries"))!;
        return (await Admin.GetFromJsonAsync<JournalEntryDto>($"/api/accounting/entries/{list.Single(x => x.Number == number).Id}"))!;
    }

    private static (string, decimal, decimal) Line(JournalEntryDto e, string account) => e.Lines.Where(l => l.AccountCode == account).Select(l => (l.AccountCode, l.Debit, l.Credit)).Single();

    private async Task Param(string key, string value = "true")
    {
        var res = await Admin.PostAsJsonAsync("/api/parameters", new { key, validFrom = "2026-01-01", value, source = "Designación de prueba" });
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
    }

    private async Task<string> Xml(string number)
    {
        var doc = (await Docs()).Single(d => d.Number == number);
        return Encoding.UTF8.GetString(await Admin.GetByteArrayAsync($"/api/einvoicing/documents/{doc.Id}/xml"));
    }

    private async Task Padron(string kind, string content) =>
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsJsonAsync($"/api/tax-registry/{kind}", new { content })).StatusCode);

    private async Task<OpenItemDto> PayableInvoice(string number = "9")
    {
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/purchasing/setup/apply-defaults", null)).StatusCode);
        var created = await Admin.PostAsJsonAsync("/api/masterdata/partners", new SavePartnerRequest(false, true, "6", "20131312955", "Proveedor SAC", null, null, null, null, 30, 0m, "PEN", true, null));
        var supplier = (await created.Content.ReadFromJsonAsync<PartnerDto>())!.Id;
        var expense = await Admin.PostAsJsonAsync("/api/purchasing/expenses", new ExpenseRequest(supplier, "01", "F001", number, D, null, null, "636", "Servicio", 1000m, true, null, false));
        Assert.True(expense.StatusCode == HttpStatusCode.Created, await expense.Content.ReadAsStringAsync());
        return (await Admin.Open("payable")).Single();
    }

    [RequiresPostgresFact]
    public async Task Empresa_nueva_usa_las_subcuentas_del_IGV_y_registra_retencion_y_percepcion_al_cobrar()
    {
        await Prepare(docNumber: Client);
        var chart = await Chart();
        Assert.False(chart.Single(a => a.Code == "4011").IsPosting);
        Assert.All(new[] { "40111", "40113", "40114" }, code => Assert.True(chart.Single(a => a.Code == code).IsPosting));

        var invoice = await Issue(await ConfirmedOrder(10));                                            // 1180
        var item = (await Admin.Open()).Single(i => i.Number == invoice.Number);
        var account = await Admin.CashAccount();
        // retención mal calculada y retención sin comprobante
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, new PaymentLineInput(item.Id, 590m, 50m, 0, "R001-1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, new PaymentLineInput(item.Id, 590m, 17.70m))).StatusCode);

        // percibir exige ser agente de percepción
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, new PaymentLineInput(item.Id, 590m, 0, 11.80m))).StatusCode);
        await Param("tax.perception_agent");

        var retained = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 590m, 17.70m, 0, "R001-1"));
        Assert.Equal(572.30m, retained.Amount);
        Assert.Equal(("40114", 17.70m, 0m), Line(await Entry(retained.JournalNumber), "40114"));
        var perceived = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 590m, 0, 11.80m));
        Assert.Equal(601.80m, perceived.Amount);
        // La empresa percibe: emite el comprobante de percepción y SUNAT (emulador) lo acepta.
        Assert.Equal(("P001-00000001", "accepted"), (perceived.ElectronicNumber, perceived.ElectronicStatus));
        var xml = await Xml("P001-00000001");
        Assert.Contains("<sac:SUNATPerceptionSystemCode>01</sac:SUNATPerceptionSystemCode>", xml);
        Assert.Contains("<sac:SUNATTotalCashed currencyID=\"PEN\">601.80</sac:SUNATTotalCashed>", xml);
        Assert.Contains($"<cbc:ID schemeID=\"01\">{invoice.Number}</cbc:ID>", xml);
        Assert.Equal(("40113", 0m, 11.80m), Line(await Entry(perceived.JournalNumber), "40113"));
        Assert.DoesNotContain(await Admin.Open(), i => i.Number == invoice.Number);
    }

    [RequiresPostgresFact]
    public async Task Como_agente_de_retencion_retiene_al_pagar_y_registra_la_percepcion_del_proveedor()
    {
        await Prepare();
        var item = await PayableInvoice();
        var account = await Admin.CashAccount();

        var line = new PaymentLineInput(item.Id, 1180m, 35.40m);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, line)).StatusCode);      // todavía no es agente
        await Param("tax.retention_agent");
        // un proveedor del padrón de buenos contribuyentes está excluido de la retención
        await Padron("good_taxpayer", "RUC|RAZON SOCIAL|A PARTIR DEL\n20131312955|PROVEEDOR SAC|01/01/2026");
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, line)).StatusCode);
        await Padron("good_taxpayer", "20100070970|OTRO");
        var paid = await Admin.Paid(account.Id, line);
        Assert.Equal(1144.60m, paid.Amount);
        Assert.Equal(("40114", 0m, 35.40m), Line(await Entry(paid.JournalNumber), "40114"));

        Assert.Equal(("R001-00000001", "accepted"), (paid.ElectronicNumber, paid.ElectronicStatus));
        var xml = await Xml("R001-00000001");
        Assert.Contains("<sac:SUNATRetentionPercent>3.00</sac:SUNATRetentionPercent>", xml);
        Assert.Contains("<sac:SUNATTotalPaid currencyID=\"PEN\">1144.60</sac:SUNATTotalPaid>", xml);
        Assert.Equal("R001-00000001", paid.Lines.Single().Certificate);

        // Aceptado: revertir el pago presenta el resumen de reversiones y revierte al aceptarse.
        var reversal = await Admin.PostAsJsonAsync($"/api/treasury/payments/{paid.Id}/reverse", new ReversePaymentRequest("Se pagó con percepción"));
        Assert.True(reversal.IsSuccessStatusCode, await reversal.Content.ReadAsStringAsync());
        Assert.True((await reversal.Content.ReadFromJsonAsync<PaymentDto>())!.IsReversed);
        var batch = (await Admin.GetFromJsonAsync<BatchInfo[]>("/api/einvoicing/batches"))!.Single();
        Assert.StartsWith("RR-", batch.Code);
        Assert.Equal("accepted", batch.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, new PaymentLineInput(item.Id, 1180m, 0, 23.60m))).StatusCode);   // falta el comprobante
        var perceived = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 1180m, 0, 23.60m, "P001-5"));
        Assert.Equal(1203.60m, perceived.Amount);
        Assert.Equal(("40113", 23.60m, 0m), Line(await Entry(perceived.JournalNumber), "40113"));
    }

    [RequiresPostgresFact]
    public async Task Empresa_con_el_plan_anterior_conserva_la_4011_y_no_recibe_subcuentas()
    {
        // Plan anterior: la 4011 ya existe como cuenta de detalle antes de volver a cargar la plantilla.
        await Admin.PostAsJsonAsync("/api/accounting/accounts", new CreateAccountRequest("40", "Tributos por pagar", "credit", false));
        var created = await Admin.PostAsJsonAsync("/api/accounting/accounts", new CreateAccountRequest("4011", "IGV", "credit", true));
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        await Prepare();
        var chart = await Chart();
        Assert.True(chart.Single(a => a.Code == "4011").IsPosting);
        Assert.DoesNotContain(chart, a => a.Code is "40111" or "40113" or "40114");

        var invoice = await Issue(await ConfirmedOrder(10));
        Assert.Equal(("4011", 0m, 180m), Line(await Entry(invoice.JournalNumber!), "4011"));
        var item = (await Admin.Open()).Single(i => i.Number == invoice.Number);
        var paid = await Admin.Paid((await Admin.CashAccount()).Id, new PaymentLineInput(item.Id, 590m, 17.70m, 0, "R001-1"));
        Assert.Equal(("4011", 17.70m, 0m), Line(await Entry(paid.JournalNumber), "4011"));
    }

    [RequiresPostgresFact]
    public async Task Venta_al_contado_con_percepcion_en_factura_y_boleta()
    {
        await Prepare(docNumber: Client);
        Task<HttpResponseMessage> Sell(Guid order, string series, DateOnly due) =>
            Admin.PostAsJsonAsync($"/api/sales/orders/{order}/invoice", new InvoiceRequest(series, D, due, PerceptionRegime: "01"));
        var order = await ConfirmedOrder(10);
        Assert.Equal(HttpStatusCode.Conflict, (await Sell(order, "F001", D)).StatusCode);                  // todavía no es agente
        await Param("tax.perception_agent");
        Assert.Equal(HttpStatusCode.Conflict, (await Sell(order, "F001", D.AddDays(30))).StatusCode);      // al crédito se percibe al cobrar
        await Padron("perception_exempt", Client + ";CLIENTE SAC");
        Assert.Equal(HttpStatusCode.Conflict, (await Sell(order, "F001", D)).StatusCode);                  // cliente exceptuado
        await Padron("perception_exempt", Ruc + ";OTRO");

        var res = await Sell(order, "F001", D);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var invoice = (await res.Content.ReadFromJsonAsync<InvoiceDto>())!;
        Assert.Equal(23.60m, invoice.PerceptionAmount);                          // 2 % de 1180
        Assert.Equal("accepted", invoice.Electronic!.Status);
        var xml = await Xml(invoice.Number);
        Assert.Contains("listID=\"2001\"", xml);
        Assert.Contains("languageLocaleID=\"2000\"", xml);
        Assert.Contains("<cbc:AllowanceChargeReasonCode>51</cbc:AllowanceChargeReasonCode>", xml);
        Assert.Contains("<cbc:ID>Percepcion</cbc:ID><cbc:Amount currencyID=\"PEN\">1203.60</cbc:Amount>", xml.Replace("\r", "").Replace("\n", "").Replace("> <", "><").Replace(">      <", "><"));
        var entry = await Entry(invoice.JournalNumber!);
        Assert.Equal(("1212", 1203.60m, 0m), Line(entry, "1212"));
        Assert.Equal(("40113", 0m, 23.60m), Line(entry, "40113"));
        var item = (await Admin.Open()).Single(i => i.Number == invoice.Number);
        Assert.Equal(1203.60m, item.Balance);
        // ya percibida: no se vuelve a percibir al cobrar
        var account = await Admin.CashAccount();
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, new PaymentLineInput(item.Id, 100m, 0, 2m))).StatusCode);

        var boleta = await Sell(await ConfirmedOrder(1), "B001", D);
        Assert.True(boleta.StatusCode == HttpStatusCode.Created, await boleta.Content.ReadAsStringAsync());
        var summary = await Admin.PostAsJsonAsync("/api/einvoicing/summaries", new CreateSummaryRequest(D));
        Assert.True(summary.IsSuccessStatusCode, await summary.Content.ReadAsStringAsync());
        var batch = (await summary.Content.ReadFromJsonAsync<BatchInfo[]>())!.Single();
        Assert.Equal("accepted", batch.Status);
        var sent = Encoding.UTF8.GetString(await Admin.GetByteArrayAsync($"/api/einvoicing/batches/{batch.Id}/xml"));
        Assert.Contains("SUNATPerceptionSummaryDocumentReference", sent);
    }

    [RequiresPostgresFact]
    public async Task Percepcion_de_importacion_va_a_la_40113_y_se_puede_revertir()
    {
        await Prepare();
        var account = await Admin.CashAccount();
        var res = await Admin.PostAsJsonAsync("/api/treasury/import-perceptions", new ImportPerceptionRequest(D, account.Id, "118-2026-10-001234", 350m));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var paid = (await res.Content.ReadFromJsonAsync<PaymentDto>())!;
        var entry = await Entry(paid.JournalNumber);
        Assert.Equal(("40113", 350m, 0m), Line(entry, "40113"));
        Assert.Equal(("1041", 0m, 350m), Line(entry, "1041"));
        Assert.Equal(HttpStatusCode.OK, (await Admin.Reverse(paid.Id)).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Agente_de_retencion_debe_retener_o_declarar_que_no_esta_sujeto()
    {
        await Prepare();
        var item = await PayableInvoice();                                  // 1180 con IGV
        var account = await Admin.CashAccount();
        Assert.Equal(HttpStatusCode.Created, (await Admin.Pay(account.Id, new PaymentLineInput(item.Id, 100m))).StatusCode);   // aún no es agente
        await Param("tax.retention_agent");
        var plain = await Admin.Pay(account.Id, new PaymentLineInput(item.Id, 500m));
        Assert.Equal(HttpStatusCode.Conflict, plain.StatusCode);
        Assert.Contains("debe retener 15.00", await plain.Content.ReadAsStringAsync());
        var exempt = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 500m, NoRetention: true));   // operación no sujeta, lo declara quien paga
        Assert.Equal(500m, exempt.Amount);
        Assert.Equal(485m, (await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 500m, 15m))).Amount);   // reteniendo, el pago sale
    }

    [RequiresPostgresFact]
    public async Task Pago_de_tributos_y_traspaso_mueven_la_cuenta_contable_y_se_revierten_juntos()
    {
        await Prepare();
        var bank = await Admin.CashAccount();
        var cash = await Admin.CashAccount("CAJA", "101");
        // Pago de IGV con cargo al banco: Dr 40111 / Cr 104
        var tax = await Admin.PostAsJsonAsync("/api/treasury/tax-payments", new TaxPaymentRequest(null, bank.Id, "40111", 100m, "PDT 621"));
        Assert.True(tax.StatusCode == HttpStatusCode.Created, await tax.Content.ReadAsStringAsync());
        var taxPaid = (await tax.Content.ReadFromJsonAsync<PaymentDto>())!;
        var taxEntry = await Entry(taxPaid.JournalNumber);
        Assert.Equal(("40111", 100m, 0m), Line(taxEntry, "40111"));
        Assert.Equal(("1041", 0m, 100m), Line(taxEntry, "1041"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/treasury/tax-payments", new TaxPaymentRequest(null, bank.Id, "6011", 10m, null))).StatusCode);

        // Traspaso del banco a la caja: dos movimientos y un solo asiento
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/treasury/transfers", new TransferRequest(null, bank.Id, bank.Id, 10m, null))).StatusCode);
        var tr = await Admin.PostAsJsonAsync("/api/treasury/transfers", new TransferRequest(null, bank.Id, cash.Id, 40m, "Liberación"));
        Assert.True(tr.StatusCode == HttpStatusCode.Created, await tr.Content.ReadAsStringAsync());
        var moved = (await tr.Content.ReadFromJsonAsync<PaymentDto>())!;
        var trEntry = await Entry(moved.JournalNumber);
        Assert.Equal(("101", 40m, 0m), Line(trEntry, "101"));
        Assert.Equal(("1041", 0m, 40m), Line(trEntry, "1041"));
        var cashMovements = (await Admin.GetFromJsonAsync<AccountMovementsDto>($"/api/treasury/accounts/{cash.Id}/movements"))!;
        Assert.Equal(40m, cashMovements.Closing);

        Assert.Equal(HttpStatusCode.OK, (await Admin.Reverse(moved.Id)).StatusCode);
        Assert.Equal(0m, (await Admin.GetFromJsonAsync<AccountMovementsDto>($"/api/treasury/accounts/{cash.Id}/movements"))!.Closing);
        Assert.Equal(-100m, (await Admin.GetFromJsonAsync<AccountMovementsDto>($"/api/treasury/accounts/{bank.Id}/movements"))!.Closing);
    }
}
