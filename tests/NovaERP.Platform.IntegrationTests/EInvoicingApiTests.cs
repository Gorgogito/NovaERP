using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovaERP.Modules.EInvoicing;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.OseEmulator;

namespace NovaERP.Platform.IntegrationTests;

/// <summary>Base con un cliente, artículos y stock listos para facturar.</summary>
public abstract class InvoicingTestBase(string slug) : TenantApiTestBase(slug)
{
    protected static readonly DateOnly D = new(2026, 12, 5);
    protected Guid Customer, Goods, Wh;
    protected const string Ruc = "20100070970";

    protected async Task Prepare(bool issuer = true, string docType = "6", string? docNumber = Ruc)
    {
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/accounting/accounts/load-template", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/sales/setup/apply-defaults", null)).StatusCode);
        if (issuer) Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto(Ruc, "EMPRESA DE PRUEBA SAC", "PRUEBA", "Av. Principal 123"))).StatusCode);
        var p = await Admin.PostAsJsonAsync("/api/masterdata/partners", new SavePartnerRequest(true, false, docType, docNumber, "Cliente SAC", null, null, null, null, 30, 0m, "PEN", true, null));
        Assert.Equal(HttpStatusCode.Created, p.StatusCode);
        Customer = (await p.Content.ReadFromJsonAsync<PartnerDto>())!.Id;
        Goods = (await (await Admin.PostAsJsonAsync("/api/masterdata/items", new SaveItemRequest("MERC-1", "MERC-1", "inventory", "NIU", true, true, "taxed", 100m, "PEN", true, null))).Content.ReadFromJsonAsync<ItemDto>())!.Id;
        Wh = (await (await Admin.PostAsJsonAsync("/api/inventory/warehouses", new SaveWarehouseRequest("ALM1", "Almacén 1", true))).Content.ReadFromJsonAsync<WarehouseDto>())!.Id;
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync("/api/inventory/movements", new CreateMovementRequest("receipt", new DateOnly(2026, 12, 1), null, null, [new MovementLineDraft(Goods, Wh, 50m, 60m)]))).StatusCode);
    }

    protected async Task<Guid> ConfirmedOrder(decimal qty = 1)
    {
        var o = (await (await Admin.PostAsJsonAsync("/api/sales/orders", new SaveOrderRequest("order", Customer, D, null, null, [new OrderLineInput(Goods, Wh, qty, null, 0)]))).Content.ReadFromJsonAsync<OrderDto>())!;
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/sales/orders/{o.Id}/confirm", null)).StatusCode);
        return o.Id;
    }

    protected Task<HttpResponseMessage> Invoice(Guid orderId, string series = "F001", DateOnly? due = null) =>
        Admin.PostAsJsonAsync($"/api/sales/orders/{orderId}/invoice", new InvoiceRequest(series, D, due));

    protected async Task<InvoiceDto> Issue(Guid orderId, string series = "F001", DateOnly? due = null)
    {
        var res = await Invoice(orderId, series, due);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<InvoiceDto>())!;
    }

    protected Task<ElectronicDocInfo[]> Docs(string? status = null) =>
        Admin.GetFromJsonAsync<ElectronicDocInfo[]>("/api/einvoicing/documents" + (status is null ? "" : "?status=" + status))!;

    protected OseEmulatorGateway Ose => (OseEmulatorGateway)Factory.Services.GetRequiredService<IOseGateway>();
}

public class EInvoicingApiTests() : InvoicingTestBase("einv")
{
    [RequiresPostgresFact]
    public async Task Sin_vencimiento_se_aplica_el_plazo_de_pago_del_cliente()
    {
        await Prepare();                                                                    // cliente a 30 días
        Assert.Equal(D.AddDays(30), (await Issue(await ConfirmedOrder())).DueDate);
        Assert.Equal(D, (await Issue(await ConfirmedOrder(), due: D)).DueDate);             // el indicado manda
    }

    [RequiresPostgresFact]
    public async Task Factura_emitida_se_firma_se_envia_y_queda_aceptada_con_CDR_de_simulacion()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(2));
        Assert.Equal("accepted", inv.Electronic!.Status);
        Assert.Equal("0", inv.Electronic.ResponseCode); Assert.Equal("SIMULACION", inv.Electronic.Environment); Assert.Equal(1, inv.Electronic.Attempts);
        Assert.Contains("[SIMULACION]", inv.Electronic.ResponseDescription);

        var doc = (await Docs()).Single();
        Assert.Equal((inv.Number, "01"), (doc.Number, doc.DocTypeCode));

        var xml = await Admin.GetAsync($"/api/einvoicing/documents/{doc.Id}/xml");
        var text = await xml.Content.ReadAsStringAsync();
        Assert.Contains("<Signature", text); Assert.Contains("Id=\"SignSUNAT\"", text); Assert.Contains("rsa-sha256", text); Assert.Contains("F001-00000001", text); Assert.Contains($">{Ruc}<", text);

        var cdr = await Admin.GetAsync($"/api/einvoicing/documents/{doc.Id}/cdr");
        using var z = new ZipArchive(new MemoryStream(await cdr.Content.ReadAsByteArrayAsync()));
        Assert.Equal($"R-{Ruc}-01-F001-00000001.xml", z.Entries.Single().Name);
        Assert.Equal(HttpStatusCode.OK, (await Admin.GetAsync($"/api/sales/invoices/{inv.Id}")).StatusCode);
        Assert.Equal("accepted", (await Admin.GetFromJsonAsync<InvoiceDto>($"/api/sales/invoices/{inv.Id}"))!.Electronic!.Status);
    }

    [RequiresPostgresFact]
    public async Task Factura_a_credito_incluye_la_fecha_de_vencimiento_y_se_acepta()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder(), due: D.AddDays(30));
        Assert.Equal("accepted", inv.Electronic!.Status);
        var xml = await Admin.GetStringAsync($"/api/einvoicing/documents/{inv.Electronic.DocumentId}/xml");
        Assert.Contains("Credito", xml); Assert.Contains("Cuota001", xml); Assert.Contains("<cbc:DueDate>2027-01-04</cbc:DueDate>", xml);
    }

    [RequiresPostgresFact]
    public async Task Sin_datos_del_emisor_o_con_cliente_sin_RUC_no_se_factura_y_no_se_consume_nada()
    {
        await Prepare(issuer: false);
        var order = await ConfirmedOrder();
        Assert.Equal(HttpStatusCode.Conflict, (await Invoice(order)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto(Ruc, "EMPRESA SAC", null, null))).StatusCode);
        Assert.Equal("F001-00000001", (await Issue(order)).Number);                                   // no se perdió el número ni el stock
        Assert.Equal(49m, (await Admin.GetFromJsonAsync<StockRow[]>($"/api/inventory/stock?itemId={Goods}&warehouseId={Wh}"))!.Single().Quantity);
    }

    [RequiresPostgresFact]
    public async Task Cliente_con_DNI_no_recibe_factura()
    {
        await Prepare(docType: "1", docNumber: "12345678");
        Assert.Equal(HttpStatusCode.Conflict, (await Invoice(await ConfirmedOrder())).StatusCode);
        Assert.Empty(await Docs());
    }

    [RequiresPostgresFact]
    public async Task OSE_caido_no_impide_emitir_y_el_reintento_lo_acepta()
    {
        await Prepare();
        Ose.InjectNext(new Fault.Unavailable());
        var inv = await Issue(await ConfirmedOrder());
        Assert.Equal("send_error", inv.Electronic!.Status); Assert.Equal(1, inv.Electronic.Attempts); Assert.NotNull(inv.Electronic.LastError);
        Assert.Single(await Docs("send_error"));

        var res = await Admin.PostAsync($"/api/einvoicing/documents/{inv.Electronic.DocumentId}/send", null);
        var info = (await res.Content.ReadFromJsonAsync<ElectronicDocInfo>())!;
        Assert.Equal(("accepted", 2), (info.Status, info.Attempts));
        // reenviar uno ya aceptado no hace nada
        var again = (await (await Admin.PostAsync($"/api/einvoicing/documents/{inv.Electronic.DocumentId}/send", null)).Content.ReadFromJsonAsync<ElectronicDocInfo>())!;
        Assert.Equal(2, again.Attempts);
    }

    [RequiresPostgresFact]
    public async Task Rechazo_del_OSE_es_definitivo_y_no_se_reintenta()
    {
        await Prepare();
        Ose.InjectNext(new Fault.Reject("EMU-900", "Rechazo de prueba"));
        var inv = await Issue(await ConfirmedOrder());
        Assert.Equal(("rejected", "EMU-900"), (inv.Electronic!.Status, inv.Electronic.ResponseCode));
        var again = (await (await Admin.PostAsync($"/api/einvoicing/documents/{inv.Electronic.DocumentId}/send", null)).Content.ReadFromJsonAsync<ElectronicDocInfo>())!;
        Assert.Equal(("rejected", 1), (again.Status, again.Attempts));
        var batch = (await (await Admin.PostAsync("/api/einvoicing/documents/send-pending", null)).Content.ReadFromJsonAsync<ElectronicDocInfo[]>())!;
        Assert.Empty(batch);
    }

    [RequiresPostgresFact]
    public async Task Envio_en_lote_reintenta_los_pendientes()
    {
        await Prepare();
        Ose.InjectNext(new Fault.Unavailable()); Ose.InjectNext(new Fault.Unavailable());
        await Issue(await ConfirmedOrder(), "F001"); await Issue(await ConfirmedOrder(), "F001");
        Assert.Equal(2, (await Docs("send_error")).Length);
        var batch = (await (await Admin.PostAsync("/api/einvoicing/documents/send-pending", null)).Content.ReadFromJsonAsync<ElectronicDocInfo[]>())!;
        Assert.All(batch, d => Assert.Equal("accepted", d.Status)); Assert.Equal(2, batch.Length);
        Assert.Empty(await Docs("send_error"));
    }

    [RequiresPostgresFact]
    public async Task Envios_simultaneos_producen_un_solo_intento()
    {
        await Prepare();
        Ose.InjectNext(new Fault.Unavailable());
        var inv = await Issue(await ConfirmedOrder());
        var svc = Factory.Services.GetRequiredService<IElectronicInvoicing>();
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var c = new NpgsqlConnection(TenantConn); await c.OpenAsync();
            return await svc.SendAsync(c, inv.Id);
        }));
        Assert.All(results, r => Assert.NotNull(r));
        Assert.Equal("accepted", (await Docs()).Single().Status);
        Assert.Equal(2, (await Docs()).Single().Attempts);          // el intento fallido + un solo envío exitoso
        Assert.Single(Ose.Accepted);
    }

    [RequiresPostgresFact]
    public async Task Comprobante_generado_no_se_modifica_ni_se_borra()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());
        await using var conn = new NpgsqlConnection(TenantConn); await conn.OpenAsync();
        foreach (var sql in new[] { "update einvoicing.documents set xml_unsigned = '\\x00'", "update einvoicing.documents set xml_signed = '\\x00'", "update einvoicing.documents set status = 'pending'", "delete from einvoicing.documents", "truncate einvoicing.documents" })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        }
        Assert.Equal("accepted", (await Docs()).Single().Status);
        _ = inv;
    }

    [RequiresPostgresFact]
    public async Task Datos_del_emisor_se_validan_y_el_RUC_no_cambia_con_comprobantes()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Admin.GetAsync("/api/einvoicing/issuer")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto("20123456789", "X", null, null))).StatusCode);   // dígito verificador
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto(Ruc, " ", null, null))).StatusCode);
        await Prepare();
        await Issue(await ConfirmedOrder());
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto(Ruc, "NUEVA RAZON SOCIAL SAC", null, null))).StatusCode);     // mismo RUC: se puede
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto("20100066603", "OTRA SAC", null, null))).StatusCode);   // otro RUC: no
    }

    [RequiresPostgresFact]
    public async Task Permisos_de_facturacion_electronica()
    {
        await Prepare();
        await Admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("lector", "Lector", [EInvoicePermissions.Read]));
        await Admin.PostAsJsonAsync("/api/users", new CreateUserRequest("lola", "Lola", null, "Clave-Segura-67890", ["lector"]));
        var tok = (await (await Factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("einv", "lola", "Clave-Segura-67890"))).Content.ReadFromJsonAsync<TokenResponse>())!;
        var lola = Factory.CreateClient(); lola.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok.AccessToken);
        var inv = await Issue(await ConfirmedOrder());
        Assert.Equal(HttpStatusCode.OK, (await lola.GetAsync("/api/einvoicing/documents")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lola.PostAsync($"/api/einvoicing/documents/{inv.Electronic!.DocumentId}/send", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lola.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto(Ruc, "X SAC", null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.GetAsync($"/api/einvoicing/documents/{Guid.NewGuid()}")).StatusCode);
        var audit = (await Admin.GetFromJsonAsync<AuditEntryDto[]>("/api/audit?action=einvoicing"))!;
        Assert.Contains(audit, a => a.Action == "einvoicing.issuer");
    }
}

/// <summary>Sin OSE configurado: la factura se emite igual y el comprobante queda pendiente de envío.</summary>
public class EInvoicingWithoutOseTests() : InvoicingTestBase("einn")
{
    protected override string OseMode => "none";

    [RequiresPostgresFact]
    public async Task Sin_OSE_la_factura_se_emite_y_queda_pendiente_con_el_motivo()
    {
        await Prepare();
        var inv = await Issue(await ConfirmedOrder());
        Assert.Equal("pending", inv.Electronic!.Status); Assert.Equal(0, inv.Electronic.Attempts);
        Assert.Contains("OSE", inv.Electronic.LastError);
        var xml = await Admin.GetStringAsync($"/api/einvoicing/documents/{inv.Electronic.DocumentId}/xml");
        Assert.DoesNotContain("<Signature", xml);       // aún sin firmar: se firma al enviar
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.GetAsync($"/api/einvoicing/documents/{inv.Electronic.DocumentId}/cdr")).StatusCode);   // aún no hay constancia
    }
}
