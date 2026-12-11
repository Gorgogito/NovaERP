using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class BankStatementTests() : InvoicingTestBase("bankstatement")
{
    private async Task<StatementImportResult> Import(Guid account, string content)
    {
        var res = await Admin.PostAsJsonAsync($"/api/treasury/accounts/{account}/statement", new ImportStatementRequest(content));
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<StatementImportResult>())!;
    }

    private async Task<StatementView> View(Guid account) => (await Admin.GetFromJsonAsync<StatementView>($"/api/treasury/accounts/{account}/statement"))!;

    [RequiresPostgresFact]
    public async Task Importa_casa_lo_inequivoco_y_no_duplica()
    {
        await Prepare();
        await Issue(await ConfirmedOrder(10));                                         // 1180
        var account = await Admin.CashAccount();
        var item = (await Admin.Open()).Single();
        var first = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 100m));
        var second = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 200m));
        var third = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 200m));   // mismo importe: ambiguo
        var day = first.Date.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var csv = $"Banco de prueba\nFecha;Descripción;Referencia;Cargo;Abono\n{day};\"Abono; cliente\";OP1;;100,00\n{day};Abono;;;200.00\n{day};Comisión;;5.50;\nSaldo final;;;;1000\n";

        var result = await Import(account.Id, csv);
        Assert.Equal((3, 0, 1), (result.Imported, result.Duplicates, result.Matched));
        var view = await View(account.Id);
        var matched = view.Lines.Single(l => l.Amount == 100m);
        Assert.Equal((first.Number, "Abono; cliente"), (matched.PaymentNumber, matched.Description));
        Assert.Equal(-5.50m, view.Lines.Single(l => l.Description == "Comisión").Amount);
        Assert.Equal(2, view.Unmatched.Count);

        var again = await Import(account.Id, csv);
        Assert.Equal((0, 3, 0), (again.Imported, again.Duplicates, again.Matched));

        // casar, descartar y desvincular a mano
        var pending = view.Lines.Single(l => l.Amount == 200m);
        Task<HttpResponseMessage> Match(Guid line, Guid payment) => Admin.PostAsJsonAsync($"/api/treasury/statement-lines/{line}/match", new MatchLineRequest(payment));
        Assert.Equal(HttpStatusCode.Conflict, (await Match(pending.Id, first.Id)).StatusCode);                 // ya conciliado y de otro importe
        Assert.Equal(HttpStatusCode.OK, (await Match(pending.Id, third.Id)).StatusCode);
        // lo conciliado no se revierte ni se desconcilia por fuera del extracto
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Reverse(third.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/treasury/payments/{third.Id}/reconcile", new ReconcileRequest(null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/treasury/statement-lines/{pending.Id}/unmatch", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.Reverse(third.Id)).StatusCode);
        Assert.Equal(second.Id, (await View(account.Id)).Unmatched.Single().Id);

        var fee = view.Lines.Single(l => l.Amount < 0);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsJsonAsync($"/api/treasury/statement-lines/{fee.Id}/dismiss", new DismissLineRequest("Comisión registrada por asiento"))).StatusCode);
        Assert.Equal("Comisión registrada por asiento", (await View(account.Id)).Lines.Single(l => l.Id == fee.Id).DismissedReason);

        var bad = await Admin.PostAsJsonAsync($"/api/treasury/accounts/{account.Id}/statement", new ImportStatementRequest($"Fecha,Concepto,Importe\n{day},x,abc"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }
}
