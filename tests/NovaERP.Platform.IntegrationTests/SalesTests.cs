using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Approvals.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Sales;
using NovaERP.Modules.Sales.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class SalesCalculatorTests
{
    [Fact] public void Neto_de_linea_con_descuento_y_redondeo()
    {
        Assert.Equal(30m, SalesCalculator.LineNet(new(3, 10m, 0m, "taxed")));
        Assert.Equal(27m, SalesCalculator.LineNet(new(3, 10m, 10m, "taxed")));
        Assert.Equal(0.01m, SalesCalculator.LineNet(new(1, 0.005m, 0m, "taxed")));   // medio hacia arriba
    }
    [Fact] public void Totales_separan_gravado_exonerado_inafecto_y_el_IGV_va_sobre_la_base_total()
    {
        var t = SalesCalculator.Compute([new(1, 100.10m, 0, "taxed"), new(1, 100.10m, 0, "taxed"), new(1, 50m, 0, "exempt"), new(2, 10m, 0, "unaffected")], 0.18m);
        Assert.Equal(200.20m, t.Taxable); Assert.Equal(50m, t.Exempt); Assert.Equal(20m, t.Unaffected);
        Assert.Equal(36.04m, t.Igv);                       // 200.20 × 18% sobre el total, no línea a línea
        Assert.Equal(306.24m, t.Total);
    }
    [Fact] public void Validacion_de_forma()
    {
        var line = new OrderLineInput(Guid.NewGuid(), null, 1, 10m, 0);
        var ok = new SaveOrderRequest("order", Guid.NewGuid(), new DateOnly(2026, 1, 5), null, null, [line]);
        Assert.Null(OrderRules.Validate(ok, true));
        Assert.NotNull(OrderRules.Validate(ok with { DocType = "factura" }, true));
        Assert.NotNull(OrderRules.Validate(ok with { Lines = [] }, true));
        Assert.NotNull(OrderRules.Validate(ok with { ValidUntil = new DateOnly(2025, 1, 1) }, true));
        Assert.NotNull(OrderRules.Validate(ok with { Lines = [line with { Quantity = 0 }] }, true));
        Assert.NotNull(OrderRules.Validate(ok with { Lines = [line with { Quantity = 1.00001m }] }, true));
        Assert.NotNull(OrderRules.Validate(ok with { Lines = [line with { DiscountPct = 101 }] }, true));
        Assert.NotNull(OrderRules.Validate(ok with { Lines = [line with { UnitPrice = -1 }] }, true));
        Assert.NotNull(OrderRules.Validate(ok with { IssueDate = new DateOnly(2999, 1, 1) }, true));
    }
}

public class SalesApiTests() : TenantApiTestBase("sale")
{
    private const string Pw = "Clave-Segura-67890";
    private static readonly DateOnly D = new(2026, 12, 5);
    private Guid _cust, _goods, _service, _exempt, _wh;

    private async Task<Guid> Item(string code, string kind, string aff, decimal price)
    {
        var res = await Admin.PostAsJsonAsync("/api/masterdata/items", new SaveItemRequest(code, code, kind, "NIU", true, true, aff, price, "PEN", true, null));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<ItemDto>())!.Id;
    }

    private async Task Setup(bool withDefaults = true, bool withStock = true)
    {
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/accounting/accounts/load-template", null)).StatusCode);
        if (withDefaults) Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/sales/setup/apply-defaults", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto("20100070970", "EMPRESA DE PRUEBA SAC", "PRUEBA", "Av. Principal 123"))).StatusCode);
        var p = await Admin.PostAsJsonAsync("/api/masterdata/partners", new SavePartnerRequest(true, false, "6", "20100070970", "Cliente SAC", null, null, null, null, 30, 0m, "PEN", true, null));
        Assert.Equal(HttpStatusCode.Created, p.StatusCode);
        _cust = (await p.Content.ReadFromJsonAsync<PartnerDto>())!.Id;
        _goods = await Item("MERC-1", "inventory", "taxed", 100m);
        _service = await Item("SERV-1", "service", "taxed", 200m);
        _exempt = await Item("EXO-1", "non_inventory", "exempt", 50m);
        _wh = (await (await Admin.PostAsJsonAsync("/api/inventory/warehouses", new SaveWarehouseRequest("ALM1", "Almacén 1", true))).Content.ReadFromJsonAsync<WarehouseDto>())!.Id;
        if (withStock)
            Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync("/api/inventory/movements",
                new CreateMovementRequest("receipt", new DateOnly(2026, 12, 1), null, null, [new MovementLineDraft(_goods, _wh, 10m, 60m)]))).StatusCode);
    }

    private async Task<OrderDto> NewDoc(string type, params OrderLineInput[] lines)
    {
        var res = await Admin.PostAsJsonAsync("/api/sales/orders", new SaveOrderRequest(type, _cust, D, null, null, lines));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<OrderDto>())!;
    }
    private OrderLineInput G(decimal q, decimal? price = null, decimal disc = 0) => new(_goods, _wh, q, price, disc);

    private async Task<OrderDto> Confirm(Guid id)
    {
        var res = await Admin.PostAsync($"/api/sales/orders/{id}/confirm", null);
        Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<OrderDto>())!;
    }
    private Task<HttpResponseMessage> Invoice(Guid id, string series = "F001") => Admin.PostAsJsonAsync($"/api/sales/orders/{id}/invoice", new InvoiceRequest(series, D, null));

    [RequiresPostgresFact]
    public async Task Sin_configuracion_no_se_puede_crear_documentos_y_aplicar_defaults_lo_habilita()
    {
        await Setup(withDefaults: false);
        var setup = (await Admin.GetFromJsonAsync<SetupStatus>("/api/sales/setup"))!;
        Assert.False(setup.Complete);
        var res = await Admin.PostAsJsonAsync("/api/sales/orders", new SaveOrderRequest("order", _cust, D, null, null, [G(1)]));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True((await Admin.PostAsync("/api/sales/setup/apply-defaults", null)).IsSuccessStatusCode);
        Assert.True((await Admin.GetFromJsonAsync<SetupStatus>("/api/sales/setup"))!.Complete);
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync("/api/sales/orders", new SaveOrderRequest("order", _cust, D, null, null, [G(1)]))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Crear_pedido_calcula_importes_usa_precio_de_lista_y_numera()
    {
        await Setup();
        var o = await NewDoc("order", G(2, null, 10), new(_service, null, 1, null, 0), new(_exempt, null, 1, null, 0));
        Assert.Equal("PE-00000001", o.Number);
        Assert.Equal("draft", o.Status);
        Assert.Equal(180m + 200m, o.Taxable); Assert.Equal(50m, o.Exempt);
        Assert.Equal(68.4m, o.Igv); Assert.Equal(498.4m, o.Total);
        Assert.Equal("CT-00000001", (await NewDoc("quotation", G(1))).Number);
        Assert.Equal("PE-00000002", (await NewDoc("order", G(1))).Number);
    }

    [RequiresPostgresFact]
    public async Task Validaciones_de_cliente_articulo_y_almacen()
    {
        await Setup();
        Task<HttpResponseMessage> Post(SaveOrderRequest r) => Admin.PostAsJsonAsync("/api/sales/orders", r);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(new("order", Guid.NewGuid(), D, null, null, [G(1)]))).StatusCode);                 // cliente inexistente
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(new("order", _cust, D, null, null, [new(Guid.NewGuid(), _wh, 1, 1, 0)]))).StatusCode); // artículo inexistente
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(new("order", _cust, D, null, null, [new(_goods, null, 1, null, 0)]))).StatusCode);   // sin almacén
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(new("order", _cust, D, null, null, [new(_service, null, 1, 0m, 0)]))).StatusCode);   // total 0
    }

    [RequiresPostgresFact]
    public async Task Flujo_completo_cotizacion_a_factura_con_costo_de_ventas_y_asiento()
    {
        await Setup();
        var q = await NewDoc("quotation", G(4, 100m));
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsync($"/api/sales/orders/{q.Id}/confirm", null)).StatusCode);   // una cotización no se confirma
        var conv = await Admin.PostAsync($"/api/sales/orders/{q.Id}/convert", null);
        Assert.Equal(HttpStatusCode.Created, conv.StatusCode);
        var o = (await conv.Content.ReadFromJsonAsync<OrderDto>())!;
        Assert.Equal(q.Id, o.QuotationId);
        Assert.Equal("converted", (await Admin.GetFromJsonAsync<OrderDto>($"/api/sales/orders/{q.Id}"))!.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsync($"/api/sales/orders/{q.Id}/convert", null)).StatusCode);     // no se convierte dos veces

        Assert.Equal(HttpStatusCode.Conflict, (await Invoice(o.Id)).StatusCode);                  // aún en borrador
        Assert.Equal("confirmed", (await Confirm(o.Id)).Status);                                  // sin plantillas de aprobación

        var res = await Admin.PostAsJsonAsync($"/api/sales/orders/{o.Id}/invoice", new InvoiceRequest("F001", null, null));   // fecha por defecto = hoy (el pedido convertido toma la de hoy)
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var inv = (await res.Content.ReadFromJsonAsync<InvoiceDto>())!;
        Assert.Equal("F001-00000001", inv.Number);
        Assert.Equal((400m, 72m, 472m), (inv.Taxable, inv.Igv, inv.Total));
        Assert.Equal(240m, inv.CostOfSales);                                                       // 4 × 60 costo promedio
        Assert.NotNull(inv.JournalNumber); Assert.NotNull(inv.InventoryNumber);

        Assert.Equal("invoiced", (await Admin.GetFromJsonAsync<OrderDto>($"/api/sales/orders/{o.Id}"))!.Status);
        Assert.Equal(6m, (await Admin.GetFromJsonAsync<StockRow[]>($"/api/inventory/stock?itemId={_goods}&warehouseId={_wh}"))!.Single().Quantity);
        Assert.Equal(HttpStatusCode.Conflict, (await Invoice(o.Id)).StatusCode);                  // no se factura dos veces

        var moves = (await Admin.GetFromJsonAsync<MovementSummary[]>("/api/inventory/movements"))!;
        var sold = moves.Single(m => m.Number == inv.InventoryNumber);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/inventory/movements/{sold.Id}/reverse", new ReverseMovementRequest(null, null))).StatusCode);   // se anula desde el documento

        var tb = (await Admin.GetFromJsonAsync<TrialBalanceDto>("/api/accounting/reports/trial-balance?from=2026-12-01&to=2026-12-31"))!;
        decimal Net(string code) { var r = tb.Rows.Single(x => x.AccountCode == code); return r.Debit - r.Credit; }
        Assert.Equal(472m, Net("1212")); Assert.Equal(-400m, Net("70121")); Assert.Equal(-72m, Net("40111"));
        Assert.Equal(240m, Net("69121")); Assert.Equal(-240m, Net("20111"));
    }

    [RequiresPostgresFact]
    public async Task Servicios_no_mueven_stock_y_van_a_la_cuenta_de_servicios()
    {
        await Setup();
        var o = await NewDoc("order", new OrderLineInput(_service, null, 2, null, 0));
        await Confirm(o.Id);
        var inv = (await (await Invoice(o.Id)).Content.ReadFromJsonAsync<InvoiceDto>())!;
        Assert.Null(inv.InventoryNumber); Assert.Equal(0m, inv.CostOfSales);
        var tb = (await Admin.GetFromJsonAsync<TrialBalanceDto>("/api/accounting/reports/trial-balance?from=2026-12-01&to=2026-12-31"))!;
        Assert.Equal(400m, tb.Rows.Single(x => x.AccountCode == "703").Credit);
    }

    [RequiresPostgresFact]
    public async Task Stock_insuficiente_revierte_todo_y_no_consume_numero_de_factura()
    {
        await Setup();
        var big = await NewDoc("order", G(50));
        await Confirm(big.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await Invoice(big.Id)).StatusCode);
        Assert.Equal("confirmed", (await Admin.GetFromJsonAsync<OrderDto>($"/api/sales/orders/{big.Id}"))!.Status);
        Assert.Empty((await Admin.GetFromJsonAsync<InvoiceSummary[]>("/api/sales/invoices"))!);
        var ok = await NewDoc("order", G(1));
        await Confirm(ok.Id);
        Assert.Equal("F001-00000001", (await (await Invoice(ok.Id)).Content.ReadFromJsonAsync<InvoiceDto>())!.Number);   // sin saltos
    }

    [RequiresPostgresFact]
    public async Task Aprobacion_bloquea_la_confirmacion_hasta_que_otro_usuario_apruebe()
    {
        await Setup();
        await Admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("gerente", "Gerente", [ApprovalsPermissions.Read, ApprovalsPermissions.Decide]));
        await Admin.PostAsJsonAsync("/api/users", new CreateUserRequest("gina", "Gina", null, Pw, ["gerente"]));
        var tok = (await (await Factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("sale", "gina", Pw))).Content.ReadFromJsonAsync<TokenResponse>())!;
        var gina = Factory.CreateClient(); gina.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok.AccessToken);
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync("/api/approvals/templates",
            new SaveTemplateRequest("sales.order", "Pedidos grandes", true, 1000m, null, null, [new(1, ["role:gerente"], 1)]))).StatusCode);

        var small = await NewDoc("order", G(1));
        Assert.Equal("confirmed", (await Confirm(small.Id)).Status);                                  // 118 < 1000

        var o = await NewDoc("order", G(10, 150m));                                                   // 1770
        var pending = await Confirm(o.Id);
        Assert.Equal("pending_approval", pending.Status); Assert.NotNull(pending.ApprovalRequestId);
        Assert.Equal(HttpStatusCode.Conflict, (await Invoice(o.Id)).StatusCode);
        Assert.Equal("pending_approval", (await Confirm(o.Id)).Status);                              // reintentar no la salta

        Assert.Equal(HttpStatusCode.OK, (await gina.PostAsJsonAsync($"/api/approvals/requests/{pending.ApprovalRequestId}/decide", new DecideRequest("approve", "ok"))).StatusCode);
        Assert.Equal("confirmed", (await Confirm(o.Id)).Status);

        // editar un pedido pendiente reinicia el proceso
        var o2 = await NewDoc("order", G(10, 150m));
        var p2 = await Confirm(o2.Id);
        var edit = await Admin.PutAsJsonAsync($"/api/sales/orders/{o2.Id}", new SaveOrderRequest("order", _cust, D, null, null, [G(10, 160m)]));
        Assert.Equal("draft", (await edit.Content.ReadFromJsonAsync<OrderDto>())!.Status);
        Assert.Equal("cancelled", (await Admin.GetFromJsonAsync<RequestDetail>($"/api/approvals/requests/{p2.ApprovalRequestId}"))!.Summary.Status);
    }

    [RequiresPostgresFact]
    public async Task Edicion_cancelacion_y_estados_finales()
    {
        await Setup();
        var o = await NewDoc("order", G(1));
        var upd = await Admin.PutAsJsonAsync($"/api/sales/orders/{o.Id}", new SaveOrderRequest("order", _cust, D, null, "nota", [G(3)]));
        Assert.Equal(354m, (await upd.Content.ReadFromJsonAsync<OrderDto>())!.Total);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.PutAsJsonAsync($"/api/sales/orders/{Guid.NewGuid()}", new SaveOrderRequest("order", _cust, D, null, null, [G(1)]))).StatusCode);
        await Confirm(o.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PutAsJsonAsync($"/api/sales/orders/{o.Id}", new SaveOrderRequest("order", _cust, D, null, null, [G(1)]))).StatusCode);  // confirmado no se edita
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/sales/orders/{o.Id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsync($"/api/sales/orders/{o.Id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsync($"/api/sales/orders/{o.Id}/confirm", null)).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Validacion_de_serie_y_fechas_de_factura_y_comprobantes_inmutables()
    {
        await Setup();
        var o = await NewDoc("order", G(1));
        await Confirm(o.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invoice(o.Id, "X001")).StatusCode);        // ni factura (F) ni boleta (B)
        Assert.Equal(HttpStatusCode.BadRequest, (await Invoice(o.Id, "F1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync($"/api/sales/orders/{o.Id}/invoice", new InvoiceRequest("F001", new DateOnly(2026, 12, 1), null))).StatusCode); // antes del pedido
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync($"/api/sales/orders/{o.Id}/invoice", new InvoiceRequest("F001", D, new DateOnly(2026, 12, 1)))).StatusCode);
        var inv = (await (await Invoice(o.Id)).Content.ReadFromJsonAsync<InvoiceDto>())!;

        await using var conn = new Npgsql.NpgsqlConnection(TenantConn);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand("update sales.invoices set total = 1 where id = @id", conn);
        cmd.Parameters.AddWithValue("id", inv.Id);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => cmd.ExecuteNonQueryAsync());
    }

    [RequiresPostgresFact]
    public async Task Permisos_y_auditoria()
    {
        await Setup();
        await Admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("lector", "Lector", [SalesPermissions.Read]));
        await Admin.PostAsJsonAsync("/api/users", new CreateUserRequest("lola", "Lola", null, Pw, ["lector"]));
        var tok = (await (await Factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("sale", "lola", Pw))).Content.ReadFromJsonAsync<TokenResponse>())!;
        var lola = Factory.CreateClient(); lola.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok.AccessToken);
        var o = await NewDoc("order", G(1));
        Assert.Equal(HttpStatusCode.OK, (await lola.GetAsync($"/api/sales/orders/{o.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lola.PostAsJsonAsync("/api/sales/orders", new SaveOrderRequest("order", _cust, D, null, null, [G(1)]))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lola.PostAsync($"/api/sales/orders/{o.Id}/confirm", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lola.PostAsync("/api/sales/setup/apply-defaults", null)).StatusCode);
        await Confirm(o.Id); await Invoice(o.Id);
        var audit = (await Admin.GetFromJsonAsync<AuditEntryDto[]>("/api/audit?action=sales."))!;
        Assert.Contains(audit, a => a.Action == "sales.invoice"); Assert.Contains(audit, a => a.Action == "sales.confirm");
    }
}

public class SunatCodesTests
{
    [Theory]
    [InlineData("taxed", "10", "1000")]
    [InlineData("exempt", "20", "9997")]
    [InlineData("unaffected", "30", "9998")]
    public void Afectacion_se_mapea_a_catalogos_07_y_05(string aff, string code07, string tax05)
    {
        Assert.Equal(code07, Sunat.AffectationCode(aff));
        Assert.Equal(tax05, Sunat.TaxType(aff).Code);
    }
    [Fact] public void Afectacion_desconocida_falla() => Assert.Throws<ArgumentOutOfRangeException>(() => Sunat.AffectationCode("otra"));
}
