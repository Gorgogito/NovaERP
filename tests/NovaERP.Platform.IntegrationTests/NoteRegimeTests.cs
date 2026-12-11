using System.Net;
using System.Net.Http.Json;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Platform.IntegrationTests;

/// <summary>Notas de crédito sobre facturas con percepción o detracción y cuenta según el motivo (docs/contabilidad/decisiones-contables-2026-12-11.md, A5 y B7).</summary>
public class NoteRegimeTests() : InvoicingTestBase("noteregime")
{
    private const string Client = "20131312955";

    private async Task<NoteDto> Credit(Guid invoice, string reason, params NoteLineInput[] lines)
    {
        var res = await Admin.PostAsJsonAsync($"/api/sales/invoices/{invoice}/credit-notes", new NoteRequest("F001", reason, "Sustento de prueba", D, lines.Length == 0 ? null : lines));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<NoteDto>())!;
    }

    private async Task<(string, decimal, decimal)[]> Lines(string number)
    {
        var list = (await Admin.GetFromJsonAsync<JournalEntrySummary[]>("/api/accounting/entries"))!;
        var e = (await Admin.GetFromJsonAsync<JournalEntryDto>($"/api/accounting/entries/{list.Single(x => x.Number == number).Id}"))!;
        Assert.Equal(e.TotalDebit, e.TotalCredit);
        return e.Lines.Select(l => (l.AccountCode, l.Debit, l.Credit)).ToArray();
    }

    private async Task PerceptionAgent() =>
        Assert.True((await Admin.PostAsJsonAsync("/api/parameters", new { key = "tax.perception_agent", validFrom = "2026-01-01", value = "true", source = "Designación de prueba" })).IsSuccessStatusCode);

    private async Task<InvoiceDto> PerceivedInvoice(int quantity)
    {
        var res = await Admin.PostAsJsonAsync($"/api/sales/orders/{await ConfirmedOrder(quantity)}/invoice", new InvoiceRequest("F001", D, D, PerceptionRegime: "01"));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<InvoiceDto>())!;
    }

    [RequiresPostgresFact]
    public async Task Percepcion_no_cobrada_se_reduce_con_la_nota_y_la_cobrada_no_se_devuelve()
    {
        await Prepare(docNumber: Client);
        await PerceptionAgent();

        // Sin cobro: la nota total quita también la percepción (Dr 40113 / Cr 1212) y el saldo queda en cero.
        var unpaid = await PerceivedInvoice(10);                                   // 1000 + 180, percepción 23.60
        var note = await Credit(unpaid.Id, "01");
        Assert.Equal([("70121", 1000m, 0m), ("40111", 180m, 0m), ("1212", 0m, 1180m), ("40113", 23.60m, 0m), ("1212", 0m, 23.60m), ("20111", 600m, 0m), ("69121", 0m, 600m)], await Lines(note.JournalNumber));
        Assert.DoesNotContain(await Admin.Open(), i => i.Number == unpaid.Number && i.Balance != 0);

        // Cobrada: la percepción no se devuelve, el asiento no la toca y se avisa del saldo a favor.
        var paid = await PerceivedInvoice(10);
        var item = (await Admin.Open()).Single(i => i.Number == paid.Number);
        var pay = await Admin.PostAsJsonAsync("/api/treasury/payments", new PaymentRequest(D, (await Admin.CashAccount()).Id, "transfer", "OP-1", [new PaymentLineInput(item.Id, 1203.60m)]));
        Assert.Equal(HttpStatusCode.Created, pay.StatusCode);
        var back = await Credit(paid.Id, "01");
        Assert.Equal([("70121", 1000m, 0m), ("40111", 180m, 0m), ("1212", 0m, 1180m), ("20111", 600m, 0m), ("69121", 0m, 600m)], await Lines(back.JournalNumber));
        Assert.Contains(back.Warnings!, w => w.Contains("percepción cobrada por S/ 23.60") && w.Contains("no se devuelve"));
        Assert.Contains(back.Warnings!, w => w.Contains("saldo a favor"));

        // Al cierre el saldo acreedor de 1212 se presenta como pasivo (Dr 1212 / Cr 4699) y se extorna al día siguiente.
        var close = await Admin.PostAsJsonAsync("/api/treasury/customer-credit-reclassification", new ReclassificationRequest(D.AddDays(1)));
        Assert.True(close.StatusCode == HttpStatusCode.OK, await close.Content.ReadAsStringAsync());
        var result = (await close.Content.ReadFromJsonAsync<ReclassificationResult>())!;
        Assert.Equal((1180m, 1), (result.Total, result.Documents));
        Assert.Equal([("1212", 1180m, 0m), ("4699", 0m, 1180m)], await Lines(result.JournalNumber));
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/treasury/customer-credit-reclassification", new ReclassificationRequest(D.AddDays(1)))).StatusCode);
        Assert.Equal([("1212", 0m, 1180m), ("4699", 1180m, 0m)], await Lines(result.ReversalNumber));
    }

    [RequiresPostgresFact]
    public async Task Detraccion_pendiente_se_recalcula_y_el_deposito_hecho_no_se_devuelve()
    {
        await Prepare();
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto(Ruc, "EMPRESA DE PRUEBA SAC", "PRUEBA", "Av. Principal 123", "00-123-456789"))).StatusCode);
        var res = await Admin.PostAsJsonAsync($"/api/sales/orders/{await ConfirmedOrder(20)}/invoice", new InvoiceRequest("F001", D, null, "037"));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var inv = (await res.Content.ReadFromJsonAsync<InvoiceDto>())!;                 // 2360 con detracción de 283
        Assert.Equal(283m, inv.DetractionAmount);

        var note = await Credit(inv.Id, "05", new NoteLineInput(1, null, 1000m, null, null));      // rebaja de 1180 con IGV
        Assert.Contains(note.Warnings!, w => w.Contains("baja de S/ 283.00 a S/ 142.00"));
        var item = (await Admin.Open()).Single(i => i.Number == inv.Number);
        Assert.Equal(142m, item.DetractionPending);                                         // 283 × 1180 / 2360, a soles enteros
        var account = await Admin.CashAccount();
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/treasury/payments", new PaymentRequest(D, account.Id, "detraction", "123456", [new PaymentLineInput(item.Id, 143m)]))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync("/api/treasury/payments", new PaymentRequest(D, account.Id, "detraction", "123456", [new PaymentLineInput(item.Id, 142m)]))).StatusCode);

        // Con el depósito hecho, otra nota no lo devuelve: solo avisa.
        var second = await Credit(inv.Id, "05", new NoteLineInput(1, null, 500m, null, null));
        Assert.Contains(second.Warnings!, w => w.Contains("depósito de detracción de S/ 142.00") && w.Contains("no se devuelve"));
        Assert.Equal(0m, (await Admin.Open()).Single(i => i.Number == inv.Number).DetractionPending);
    }

    [RequiresPostgresFact]
    public async Task La_cuenta_de_la_nota_de_credito_depende_del_motivo()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(4));
        var returned = await Credit(inv.Id, "07", new NoteLineInput(1, 1m, null, null, null));     // devolución de una unidad
        Assert.Equal("709", (await Lines(returned.JournalNumber)).First().Item1);                 // devoluciones sobre ventas
        var discount = await Credit(inv.Id, "09", new NoteLineInput(1, null, 50m, null, null));
        Assert.Equal("741", (await Lines(discount.JournalNumber)).First().Item1);                 // descuentos concedidos
        var other = await Issue(await ConfirmedOrder(1));
        var annulled = await Credit(other.Id, "01");
        Assert.Equal("70121", (await Lines(annulled.JournalNumber)).First().Item1);               // la anulación del mismo ejercicio rebaja el ingreso
    }
}
