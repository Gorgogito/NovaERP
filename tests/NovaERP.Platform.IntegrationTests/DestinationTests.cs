using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.Accounting.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class DestinationTests() : TenantApiTestBase("destination")
{
    private static readonly DateOnly Day = new(2026, 11, 15);

    private Task<HttpResponseMessage> Rule(string prefix, params DestinationShare[] shares) => Admin.PutAsJsonAsync("/api/accounting/destinations", new DestinationRule(prefix, shares));
    private Task<HttpResponseMessage> Generate() => Admin.PostAsync("/api/accounting/periods/2026/11/destinations", null);

    [RequiresPostgresFact]
    public async Task El_gasto_del_mes_se_destina_una_vez_y_no_cambia_el_resultado()
    {
        await Admin.PostAsync("/api/accounting/accounts/load-template", null);
        var entry = await Admin.PostAsJsonAsync("/api/accounting/entries", new CreateEntryRequest(Day, "Gasto", null, [new("636", 100.01m, 0), new("101", 0, 100.01m)]));
        Assert.True(entry.StatusCode == HttpStatusCode.Created, await entry.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Conflict, (await Generate()).StatusCode);                              // sin reglas
        Assert.Equal(HttpStatusCode.BadRequest, (await Rule("63", new DestinationShare("94", 60))).StatusCode);   // no suma 100
        Assert.Equal(HttpStatusCode.BadRequest, (await Rule("70", new DestinationShare("94", 100))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Rule("63", new DestinationShare("94", 50), new DestinationShare("95", 50))).StatusCode);

        var res = await Generate();
        Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        var done = (await res.Content.ReadFromJsonAsync<DestinationResult>())!;
        var posted = (await Admin.GetFromJsonAsync<JournalEntryDto>($"/api/accounting/entries/{done.EntryId}"))!;
        Assert.Equal(100.01m, posted.TotalDebit);                                                          // el céntimo no se pierde
        Assert.Equal(["79", "94", "95"], posted.Lines.Select(l => l.AccountCode).Order());
        var income = (await Admin.GetFromJsonAsync<IncomeStatementDto>("/api/accounting/reports/income-statement?from=2026-11-01&to=2026-11-30"))!;
        Assert.Equal(-100.01m, income.NetResult);

        Assert.Equal(HttpStatusCode.Conflict, (await Generate()).StatusCode);                              // ya existe
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync($"/api/accounting/entries/{done.EntryId}/reverse", new ReverseEntryRequest(Day, "Rehacer"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Generate()).StatusCode);
    }
}
