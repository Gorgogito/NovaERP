using System.Net;
using System.Net.Http.Json;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.Modules.Treasury.Contracts;
using NovaERP.OseEmulator;

namespace NovaERP.Platform.IntegrationTests;

public class RejectedTests() : InvoicingTestBase("rejected")
{
    private Task<HttpResponseMessage> Revert(Guid id, string what = "invoices") => Admin.PostAsync($"/api/sales/{what}/{id}/revert-rejected", null);
    private async Task<decimal> Stock() => (await Admin.GetFromJsonAsync<StockRow[]>($"/api/inventory/stock?itemId={Goods}&warehouseId={Wh}"))!.Single().Quantity;
    private async Task<JournalEntrySummary[]> Entries() => (await Admin.GetFromJsonAsync<JournalEntrySummary[]>("/api/accounting/entries"))!;

    private async Task<InvoiceDto> Rejected(Guid order)
    {
        Ose.InjectNext(new Fault.Reject("EMU-900", "Rechazo de prueba"));
        var inv = await Issue(order);
        Assert.Equal("rejected", inv.Electronic!.Status);
        return inv;
    }

    [RequiresPostgresFact]
    public async Task Factura_rechazada_se_revierte_y_el_pedido_se_vuelve_a_facturar()
    {
        await Prepare();
        var order = await ConfirmedOrder(2);
        var inv = await Rejected(order);
        Assert.False(inv.Reverted);
        Assert.Single(await Admin.Open());

        var res = await Revert(inv.Id);
        Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        var after = (await res.Content.ReadFromJsonAsync<InvoiceDto>())!;
        Assert.True(after.Reverted);
        Assert.Equal("rejected", after.Electronic!.Status);
        Assert.Equal(50m, await Stock());
        var entries = await Entries();
        Assert.True(entries.Single(e => e.Number == inv.JournalNumber).IsReversed);
        Assert.Equal(2, entries.Count(e => e.Date == D));                                              // contra-asiento con la fecha del original
        Assert.Empty(await Admin.Open());
        Assert.Equal(HttpStatusCode.Conflict, (await Revert(inv.Id)).StatusCode);                      // una sola vez

        var again = await Admin.PostAsJsonAsync($"/api/sales/orders/{order}/invoice", new InvoiceRequest("F001", null, null));     // hoy: la reversa del kardex es de hoy
        Assert.True(again.StatusCode == HttpStatusCode.Created, await again.Content.ReadAsStringAsync());
        var second = (await again.Content.ReadFromJsonAsync<InvoiceDto>())!;
        Assert.Equal("F001-00000002", second.Number);                                                 // el número rechazado no se reutiliza
        Assert.Equal(second.Id, (await Admin.GetFromJsonAsync<OrderDto>($"/api/sales/orders/{order}"))!.InvoiceId);
        Assert.Equal(48m, await Stock());
    }

    [RequiresPostgresFact]
    public async Task No_se_revierte_un_aceptado_ni_uno_con_cobros()
    {
        await Prepare();
        var ok = await Issue(await ConfirmedOrder());
        Assert.Equal(HttpStatusCode.Conflict, (await Revert(ok.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Revert(Guid.NewGuid())).StatusCode);

        var inv = await Rejected(await ConfirmedOrder());
        var account = await Admin.CashAccount();
        var held = (await Admin.Open()).Single(i => i.Number == inv.Number);
        Assert.True(held.OnHold);                                                                     // rechazada: no se cobra
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.Pay(account.Id, new PaymentLineInput(held.Id, 10m))).StatusCode);

        // cobrada mientras el OSE no respondía y rechazada al reintentar
        Ose.InjectNext(new Fault.Unavailable());
        inv = await Issue(await ConfirmedOrder());
        var item = (await Admin.Open()).Single(i => i.Number == inv.Number);
        var paid = await Admin.Paid(account.Id, new PaymentLineInput(item.Id, 10m));
        Ose.InjectNext(new Fault.Reject("EMU-900", "Rechazo de prueba"));
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/einvoicing/documents/{inv.Electronic!.DocumentId}/send", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Revert(inv.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.Reverse(paid.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Revert(inv.Id)).StatusCode);

        // la unicidad del comprobante vigente por pedido sigue en la base de datos
        await using var conn = new NpgsqlConnection(TenantConn); await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            insert into sales.invoices select gen_random_uuid(), 'F999-1', order_id, partner_id, partner_name, partner_doc_type, partner_doc_number, issue_date, due_date, taxable, exempt, unaffected, igv, total,
                   cost_of_sales, journal_entry_id, journal_number, inventory_movement_id, inventory_number, created_by, created_at, doc_type_code from sales.invoices where id = @id
            """, conn);
        cmd.Parameters.AddWithValue("id", ok.Id);
        await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
    }

    [RequiresPostgresFact]
    public async Task Nota_de_credito_rechazada_se_revierte_y_deja_de_contar()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(2));
        Ose.InjectNext(new Fault.Reject("EMU-900", "Rechazo de prueba"));
        var res = await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/credit-notes", new NoteRequest("F001", "07", "Devuelve una", D, [new NoteLineInput(1, 1m, null, null, null)]));
        var note = (await res.Content.ReadFromJsonAsync<NoteDto>())!;
        Assert.Equal("rejected", note.Electronic!.Status);
        Assert.Equal(49m, await Stock());
        var listed = (await Admin.GetFromJsonAsync<InvoiceDto>($"/api/sales/invoices/{inv.Id}"))!.Notes!.Single();
        Assert.Equal(("rejected", false), (listed.ElectronicStatus, listed.IsVoided));

        var reverted = await Revert(note.Id, "notes");
        Assert.True(reverted.StatusCode == HttpStatusCode.OK, await reverted.Content.ReadAsStringAsync());
        Assert.Equal(48m, await Stock());
        Assert.True((await Admin.GetFromJsonAsync<InvoiceDto>($"/api/sales/invoices/{inv.Id}"))!.Notes!.Single().IsVoided);
        Assert.Equal(inv.Total, (await Admin.Open()).Single().Balance);
    }

    [RequiresPostgresFact]
    public async Task Anular_una_nota_de_debito_ya_cobrada_exige_revertir_el_cobro()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());
        var res = await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/debit-notes", new NoteRequest("F001", "01", "Mora", D, [new NoteLineInput(null, null, 10m, "Interés", null)]));
        var note = (await res.Content.ReadFromJsonAsync<NoteDto>())!;
        var account = await Admin.CashAccount();
        var item = (await Admin.Open()).Single();
        await Admin.Paid(account.Id, new PaymentLineInput(item.Id, item.Balance));

        var voided = await Admin.PostAsJsonAsync($"/api/sales/notes/{note.Id}/void", new VoidRequest("Error en la mora"));
        Assert.Equal(HttpStatusCode.Conflict, voided.StatusCode);
        Assert.Contains("nota de débito", await voided.Content.ReadAsStringAsync());
    }
}
