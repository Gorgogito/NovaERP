using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class IgvRegimeTests() : InvoicingTestBase("igvregimes")
{
    private async Task<AccountDto[]> Chart() => (await Admin.GetFromJsonAsync<AccountDto[]>("/api/accounting/accounts"))!;

    private async Task<JournalEntryDto> Entry(string number)
    {
        var list = (await Admin.GetFromJsonAsync<JournalEntrySummary[]>("/api/accounting/entries"))!;
        return (await Admin.GetFromJsonAsync<JournalEntryDto>($"/api/accounting/entries/{list.Single(x => x.Number == number).Id}"))!;
    }

    private static (string, decimal, decimal) Line(JournalEntryDto e, string account) => e.Lines.Where(l => l.AccountCode == account).Select(l => (l.AccountCode, l.Debit, l.Credit)).Single();

    [RequiresPostgresFact]
    public async Task Empresa_nueva_usa_las_subcuentas_del_IGV_y_registra_retencion_y_percepcion_al_cobrar()
    {
        await Prepare();
        var chart = await Chart();
        Assert.False(chart.Single(a => a.Code == "4011").IsPosting);
        Assert.All(new[] { "40111", "40113", "40114" }, code => Assert.True(chart.Single(a => a.Code == code).IsPosting));

        var invoice = await Issue(await ConfirmedOrder(10));                                            // 1180
        var item = (await Admin.Open()).Single(i => i.Number == invoice.Number);
        var account = await Admin.CashAccount();
        // retención mal calculada y retención sin comprobante
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, new PaymentLineInput(item.Id, 590m, 50m, 0, "R001-1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, new PaymentLineInput(item.Id, 590m, 17.70m))).StatusCode);

        var retained = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 590m, 17.70m, 0, "R001-1"));
        Assert.Equal(572.30m, retained.Amount);
        Assert.Equal(("40114", 17.70m, 0m), Line(await Entry(retained.JournalNumber), "40114"));
        var perceived = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 590m, 0, 11.80m));
        Assert.Equal(601.80m, perceived.Amount);
        Assert.Equal(("40113", 0m, 11.80m), Line(await Entry(perceived.JournalNumber), "40113"));
        Assert.DoesNotContain(await Admin.Open(), i => i.Number == invoice.Number);
    }

    [RequiresPostgresFact]
    public async Task Como_agente_de_retencion_retiene_al_pagar_y_registra_la_percepcion_del_proveedor()
    {
        await Prepare();
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/purchasing/setup/apply-defaults", null)).StatusCode);
        var created = await Admin.PostAsJsonAsync("/api/masterdata/partners", new SavePartnerRequest(false, true, "6", "20131312955", "Proveedor SAC", null, null, null, null, 30, 0m, "PEN", true, null));
        var supplier = (await created.Content.ReadFromJsonAsync<PartnerDto>())!.Id;
        var expense = await Admin.PostAsJsonAsync("/api/purchasing/expenses", new ExpenseRequest(supplier, "01", "F001", "9", D, null, null, "636", "Servicio", 1000m, true, null, false));
        Assert.True(expense.StatusCode == HttpStatusCode.Created, await expense.Content.ReadAsStringAsync());
        var item = (await Admin.GetFromJsonAsync<OpenItemDto[]>("/api/treasury/open-items?kind=payable"))!.Single();
        var account = await Admin.CashAccount();

        var line = new PaymentLineInput(item.Id, 1180m, 35.40m);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, line)).StatusCode);      // todavía no es agente
        var agent = await Admin.PostAsJsonAsync("/api/parameters", new { key = "tax.retention_agent", validFrom = "2026-01-01", value = "true", source = "Designación de prueba" });
        Assert.True(agent.IsSuccessStatusCode, await agent.Content.ReadAsStringAsync());
        var paid = await Admin.Paid(account.Id, line);
        Assert.Equal(1144.60m, paid.Amount);
        Assert.Equal(("40114", 0m, 35.40m), Line(await Entry(paid.JournalNumber), "40114"));

        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsJsonAsync($"/api/treasury/payments/{paid.Id}/reverse", new ReversePaymentRequest("Se pagó con percepción"))).StatusCode);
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
}
