using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.OseEmulator;

namespace NovaERP.Platform.IntegrationTests;

public class BoletaTests() : InvoicingTestBase("bole")
{
    private Task<BatchInfo[]> Batches() => Admin.GetFromJsonAsync<BatchInfo[]>("/api/einvoicing/batches")!;
    private Task<HttpResponseMessage> Summarize(DateOnly? date = null) => Admin.PostAsJsonAsync("/api/einvoicing/summaries", new CreateSummaryRequest(date ?? D));

    private async Task<BatchInfo> Process(Guid id)
    {
        var res = await Admin.PostAsync($"/api/einvoicing/batches/{id}/process", null);
        Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<BatchInfo>())!;
    }

    [RequiresPostgresFact]
    public async Task Boleta_a_cliente_con_DNI_queda_pendiente_y_se_acepta_con_el_resumen_diario()
    {
        await Prepare(docType: "1", docNumber: "12345678");
        var inv = await Issue(await ConfirmedOrder(2), "B001");
        Assert.Equal(("03", "B001-00000001", "pending", 0), (inv.DocTypeCode, inv.Number, inv.Electronic!.Status, inv.Electronic.Attempts));
        Assert.NotNull(inv.JournalNumber); Assert.NotNull(inv.InventoryNumber);

        // no se envía suelta, ni en el envío en lote
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsync($"/api/einvoicing/documents/{inv.Electronic.DocumentId}/send", null)).StatusCode);
        Assert.Empty((await (await Admin.PostAsync("/api/einvoicing/documents/send-pending", null)).Content.ReadFromJsonAsync<ElectronicDocInfo[]>())!);

        var res = await Summarize();
        Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        var batch = (await res.Content.ReadFromJsonAsync<BatchInfo[]>())!.Single();
        Assert.Equal(("summary", "accepted", "0", 1, "SIMULACION"), (batch.Kind, batch.Status, batch.ResponseCode, batch.Documents, batch.Environment));
        Assert.StartsWith("RC-", batch.Code); Assert.EndsWith("-1", batch.Code);

        var doc = (await Docs()).Single();
        Assert.Equal(("accepted", "summary", "SIMULACION"), (doc.Status, doc.Delivery, doc.Environment));

        var xml = await Admin.GetStringAsync($"/api/einvoicing/batches/{batch.Id}/xml");
        Assert.Contains("SummaryDocuments", xml); Assert.Contains(">B001-00000001<", xml); Assert.Contains("Id=\"SignSUNAT\"", xml);
        Assert.Contains(">236.00<", xml); Assert.Contains(">12345678<", xml);

        // la constancia de la boleta es la del resumen
        var cdr = await Admin.GetAsync($"/api/einvoicing/documents/{doc.Id}/cdr");
        using var z = new ZipArchive(new MemoryStream(await cdr.Content.ReadAsByteArrayAsync()));
        Assert.Contains("-RC-", z.Entries.Single().Name);

        Assert.Equal(HttpStatusCode.Conflict, (await Summarize()).StatusCode);      // ya no queda nada por informar
    }

    [RequiresPostgresFact]
    public async Task Boleta_sin_documento_solo_hasta_el_monto_configurado()
    {
        await Prepare(docType: "0", docNumber: null);
        var big = await ConfirmedOrder(6);                                          // 708 > 700
        Assert.Equal(HttpStatusCode.Conflict, (await Invoice(big, "B001")).StatusCode);
        var inv = await Issue(await ConfirmedOrder(5), "B001");                     // 590
        Assert.Equal("B001-00000001", inv.Number);                                  // el intento rechazado no consumió número
        var batch = (await (await Summarize()).Content.ReadFromJsonAsync<BatchInfo[]>())!.Single();
        Assert.Equal("accepted", batch.Status);
    }

    [RequiresPostgresFact]
    public async Task Ticket_en_proceso_y_fallas_del_OSE_se_reintentan_sin_duplicar_el_resumen()
    {
        await Prepare(docType: "1", docNumber: "12345678");
        await Issue(await ConfirmedOrder(), "B001"); await Issue(await ConfirmedOrder(), "B001");

        Ose.InjectNext(new Fault.Unavailable());                                    // falla el envío
        var batch = (await (await Summarize()).Content.ReadFromJsonAsync<BatchInfo[]>())!.Single();
        Assert.Equal(("send_error", 2), (batch.Status, batch.Documents));
        Assert.Equal(HttpStatusCode.Conflict, (await Summarize()).StatusCode);      // las boletas ya van en ese envío: no se crea otro
        Assert.All(await Docs(), d => Assert.Equal("pending", d.Status));

        Ose.InjectNext(new Fault.InProcess());                                      // el envío entra (no consume la falla) y la consulta responde 98
        Ose.InjectNext(new Fault.InProcess());
        batch = await Process(batch.Id);
        batch = await Process(batch.Id);
        Assert.Equal("sent", batch.Status); Assert.NotNull(batch.Ticket); Assert.Contains("procesando", batch.LastError);

        batch = await Process(batch.Id);
        Assert.Equal(("accepted", 2), (batch.Status, batch.Attempts));              // un fallo + un envío; las consultas no cuentan
        Assert.All(await Docs(), d => Assert.Equal("accepted", d.Status));
        Assert.Equal("accepted", (await Process(batch.Id)).Status);                 // repetir no hace nada
        Assert.Single(await Batches());
    }

    [RequiresPostgresFact]
    public async Task Resumen_rechazado_deja_las_boletas_pendientes_para_uno_nuevo()
    {
        await Prepare(docType: "1", docNumber: "12345678");
        await Issue(await ConfirmedOrder(), "B001");
        Ose.InjectNext(new Fault.Reject("EMU-900", "Rechazo de prueba"));
        var first = (await (await Summarize()).Content.ReadFromJsonAsync<BatchInfo[]>())!.Single();
        Assert.Equal(("rejected", "EMU-900"), (first.Status, first.ResponseCode));
        var doc = (await Docs()).Single();
        Assert.Equal("pending", doc.Status); Assert.Contains("EMU-900", doc.LastError);

        var second = (await (await Summarize()).Content.ReadFromJsonAsync<BatchInfo[]>())!.Single();
        Assert.Equal("accepted", second.Status); Assert.EndsWith("-2", second.Code);
        Assert.Equal("accepted", (await Docs()).Single().Status);
    }

    [RequiresPostgresFact]
    public async Task Solo_se_informan_las_boletas_de_la_fecha_y_los_envios_no_se_alteran()
    {
        await Prepare(docType: "1", docNumber: "12345678");
        await Issue(await ConfirmedOrder(), "B001");
        Assert.Equal(HttpStatusCode.Conflict, (await Summarize(D.AddDays(-1))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Summarize(new DateOnly(2999, 1, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Summarize()).StatusCode);

        await using var conn = new NpgsqlConnection(TenantConn); await conn.OpenAsync();
        foreach (var sql in new[] { "update einvoicing.batches set status = 'pending'", "update einvoicing.batches set xml_signed = '\\x00'", "delete from einvoicing.batch_items",
                     "delete from einvoicing.batches", "update einvoicing.documents set summary_data = '{}'" })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        }
    }

    [RequiresPostgresFact]
    public async Task La_factura_sigue_exigiendo_RUC_y_el_asiento_de_la_boleta_cuadra()
    {
        await Prepare(docType: "1", docNumber: "12345678");
        Assert.Equal(HttpStatusCode.Conflict, (await Invoice(await ConfirmedOrder(), "F001")).StatusCode);
        var inv = await Issue(await ConfirmedOrder(), "B001");
        var entries = (await Admin.GetFromJsonAsync<JournalEntrySummary[]>("/api/accounting/entries"))!;
        var entry = (await Admin.GetFromJsonAsync<JournalEntryDto>($"/api/accounting/entries/{entries.Single(e => e.Number == inv.JournalNumber).Id}"))!;
        Assert.Equal(entry.TotalDebit, entry.TotalCredit);
        Assert.StartsWith("Boleta B001-00000001", entry.Description);
    }
}
