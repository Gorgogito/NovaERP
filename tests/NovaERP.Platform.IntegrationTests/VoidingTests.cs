using System.Net;
using System.Net.Http.Json;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.OseEmulator;

namespace NovaERP.Platform.IntegrationTests;

public class VoidingTests() : InvoicingTestBase("void")
{
    private Task<HttpResponseMessage> Void(Guid id, string reason = "Error en la operación", string what = "invoices") =>
        Admin.PostAsJsonAsync($"/api/sales/{what}/{id}/void", new VoidRequest(reason));

    private async Task<BatchInfo> Voided(Guid id, string what = "invoices")
    {
        var res = await Void(id, what: what);
        Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<BatchInfo>())!;
    }

    private Task<InvoiceDto> Get(Guid id) => Admin.GetFromJsonAsync<InvoiceDto>($"/api/sales/invoices/{id}")!;
    private async Task<StockRow> Stock() => (await Admin.GetFromJsonAsync<StockRow[]>($"/api/inventory/stock?itemId={Goods}&warehouseId={Wh}"))!.Single();
    private async Task<JournalEntrySummary[]> Entries() => (await Admin.GetFromJsonAsync<JournalEntrySummary[]>("/api/accounting/entries"))!;

    [RequiresPostgresFact]
    public async Task Baja_de_factura_se_informa_con_RA_y_revierte_asiento_y_stock()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(2));
        var batch = await Voided(inv.Id);
        Assert.Equal(("voided", "accepted", "0"), (batch.Kind, batch.Status, batch.ResponseCode));
        Assert.StartsWith("RA-", batch.Code);
        var xml = await Admin.GetStringAsync($"/api/einvoicing/batches/{batch.Id}/xml");
        Assert.Contains("VoidedDocuments", xml); Assert.Contains(">F001<", xml); Assert.Contains("Error en la operación", xml);

        var after = await Get(inv.Id);
        Assert.NotNull(after.Electronic!.VoidedAt); Assert.Equal("accepted", after.Electronic.Status); Assert.False(after.Electronic.VoidPending);
        Assert.Equal((50m, 3000m), ((await Stock()).Quantity, (await Stock()).Value));
        var original = (await Entries()).Single(e => e.Number == inv.JournalNumber);
        Assert.True(original.IsReversed);

        // anulada: ni otra baja ni notas
        Assert.Equal(HttpStatusCode.Conflict, (await Void(inv.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/credit-notes", new NoteRequest("F001", "01", "x x x", D, null))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Boleta_se_anula_por_resumen_diario_con_estado_anulado()
    {
        await Prepare(docType: "1", docNumber: "12345678");
        var inv = await Issue(await ConfirmedOrder(), "B001");
        Assert.Equal(HttpStatusCode.Conflict, (await Void(inv.Id)).StatusCode);                        // aún sin informar
        await Admin.PostAsJsonAsync("/api/einvoicing/summaries", new CreateSummaryRequest(D));

        var batch = await Voided(inv.Id);
        Assert.Equal(("summary", "accepted"), (batch.Kind, batch.Status));
        Assert.Contains("<cbc:ConditionCode>3</cbc:ConditionCode>", await Admin.GetStringAsync($"/api/einvoicing/batches/{batch.Id}/xml"));
        Assert.NotNull((await Get(inv.Id)).Electronic!.VoidedAt);
        Assert.Equal(50m, (await Stock()).Quantity);
    }

    [RequiresPostgresFact]
    public async Task Mientras_la_baja_esta_en_curso_no_se_revierte_nada_y_se_reintenta()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());
        Ose.InjectNext(new Fault.Unavailable());
        var batch = await Voided(inv.Id);
        Assert.Equal("send_error", batch.Status);
        var pending = await Get(inv.Id);
        Assert.True(pending.Electronic!.VoidPending); Assert.Null(pending.Electronic.VoidedAt);
        Assert.Equal(49m, (await Stock()).Quantity);
        Assert.Equal(HttpStatusCode.Conflict, (await Void(inv.Id)).StatusCode);                        // ya en curso
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/debit-notes",
            new NoteRequest("F001", "01", "x x x", D, [new NoteLineInput(null, null, 1m, "Interés", null)]))).StatusCode);

        var res = await Admin.PostAsync($"/api/einvoicing/batches/{batch.Id}/process", null);
        Assert.Equal("accepted", (await res.Content.ReadFromJsonAsync<BatchInfo>())!.Status);
        Assert.NotNull((await Get(inv.Id)).Electronic!.VoidedAt);
        Assert.Equal(50m, (await Stock()).Quantity);
    }

    [RequiresPostgresFact]
    public async Task Baja_rechazada_no_anula_y_puede_volver_a_pedirse()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());
        Ose.InjectNext(new Fault.Reject("EMU-900", "Rechazo de prueba"));
        Assert.Equal("rejected", (await Voided(inv.Id)).Status);
        var after = await Get(inv.Id);
        Assert.Null(after.Electronic!.VoidedAt); Assert.False(after.Electronic.VoidPending);
        Assert.Equal(49m, (await Stock()).Quantity);
        Assert.DoesNotContain(await Entries(), e => e.IsReversed);
        Assert.Equal("accepted", (await Voided(inv.Id)).Status);
    }

    [RequiresPostgresFact]
    public async Task Si_contabilidad_no_puede_revertir_no_se_marca_nada_y_se_reintenta()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());
        var now = DateTime.UtcNow.AddHours(-5);        // la reversa se fecha en hora de Perú
        await using var conn = new NpgsqlConnection(TenantConn); await conn.OpenAsync();
        await using (var close = new NpgsqlCommand($"insert into accounting.periods(year, month, status) values ({now.Year}, {now.Month}, 'closed') on conflict (year, month) do update set status = 'closed'", conn))
            await close.ExecuteNonQueryAsync();

        var batch = await Voided(inv.Id);
        Assert.Equal("sent", batch.Status); Assert.Contains("cerrado", batch.LastError);
        Assert.Null((await Get(inv.Id)).Electronic!.VoidedAt);
        Assert.Equal(49m, (await Stock()).Quantity);                                                  // tampoco quedó el stock a medias

        await using (var open = new NpgsqlCommand("update accounting.periods set status = 'open'", conn)) await open.ExecuteNonQueryAsync();
        var res = await Admin.PostAsync($"/api/einvoicing/batches/{batch.Id}/process", null);
        Assert.Equal("accepted", (await res.Content.ReadFromJsonAsync<BatchInfo>())!.Status);
        Assert.Equal(50m, (await Stock()).Quantity);
    }

    [RequiresPostgresFact]
    public async Task Reglas_plazo_notas_vigentes_y_anulacion_de_una_nota()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(2));
        Assert.Equal(HttpStatusCode.BadRequest, (await Void(inv.Id, " ")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Void(Guid.NewGuid())).StatusCode);

        var res = await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/credit-notes", new NoteRequest("F001", "07", "Devuelve una", D, [new NoteLineInput(1, 1m, null, null, null)]));
        var note = (await res.Content.ReadFromJsonAsync<NoteDto>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await Void(inv.Id)).StatusCode);                        // tiene una nota vigente
        Assert.Equal("accepted", (await Voided(note.Id, "notes")).Status);
        Assert.Equal(48m, (await Stock()).Quantity);                                                  // la devolución quedó deshecha
        Assert.True((await Get(inv.Id)).Notes!.Single().IsVoided);

        await using var conn = new NpgsqlConnection(TenantConn); await conn.OpenAsync();
        await using (var age = new NpgsqlCommand("update einvoicing.documents set accepted_at = now() - interval '9 days' where source_id = @id", conn))
        { age.Parameters.AddWithValue("id", inv.Id); await age.ExecuteNonQueryAsync(); }
        Assert.Equal(HttpStatusCode.Conflict, (await Void(inv.Id)).StatusCode);                        // fuera de plazo

        // la nota anulada no cuenta: se puede acreditar la factura completa
        var full = await Admin.PostAsJsonAsync($"/api/sales/invoices/{inv.Id}/credit-notes", new NoteRequest("F001", "01", "Anula todo", null, null));     // fecha de hoy: la reversa del kardex es de hoy
        Assert.True(full.StatusCode == HttpStatusCode.Created, await full.Content.ReadAsStringAsync());
        Assert.Equal(inv.Total, (await full.Content.ReadFromJsonAsync<NoteDto>())!.Total);

        await using (var cmd = new NpgsqlCommand("update einvoicing.documents set voided_at = null where voided_at is not null", conn))
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        await using (var cmd = new NpgsqlCommand("delete from sales.voidings", conn))
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
    }
}
