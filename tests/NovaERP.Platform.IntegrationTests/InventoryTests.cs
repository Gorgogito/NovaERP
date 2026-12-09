using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovaERP.Modules.Inventory;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class CostingTests
{
    private static readonly WeightedAverageCosting C = new();

    [Fact] public void Entrada_recalcula_el_promedio()
    {
        var r1 = C.Receive(default, 10, 5m);
        var r2 = C.Receive(r1.Balance, 10, 7m);
        Assert.Equal((20m, 120m, 6m), (r2.Balance.Quantity, r2.Balance.Value, r2.Balance.AverageCost));
    }

    [Fact] public void Salida_se_valora_al_promedio_y_deja_el_promedio_intacto()
    {
        var r = C.Issue(new(20, 120m), 5)!.Value;
        Assert.Equal((15m, 90m, -30m, 6m), (r.Balance.Quantity, r.Balance.Value, r.ValueDelta, r.UnitCost));
    }

    [Fact] public void Sin_stock_suficiente_devuelve_null()
    {
        Assert.Null(C.Issue(new(2, 10m), 3));
        Assert.Null(C.Issue(new(2, 10m), 0));
        Assert.Null(C.Issue(default, 1));
    }

    [Fact] public void Vaciar_el_stock_retira_todo_el_valor_sin_centavos_residuales()
    {
        var b = C.Receive(default, 3, 3.333333m).Balance;          // valor 10.00
        var total = 0m;
        for (var i = 0; i < 3; i++) { var r = C.Issue(b, 1)!.Value; b = r.Balance; total += -r.ValueDelta; }
        Assert.Equal(10.00m, total);
        Assert.Equal((0m, 0m), (b.Quantity, b.Value));
    }

    [Fact] public void Traslado_ingresa_exactamente_el_valor_que_salio()
    {
        var issued = C.Issue(new(3, 10m), 2)!.Value;                              // sale 6.67
        var received = C.ReceiveValue(new(1, 4m), 2, -issued.ValueDelta);
        Assert.Equal(-issued.ValueDelta + 4m, received.Balance.Value);
        Assert.Equal(10m, issued.Balance.Value + -issued.ValueDelta);             // el valor total se conserva
    }
}

public class MovementValidatorTests
{
    private static MovementLineDraft L(Guid item, Guid wh, decimal q, decimal? cost = null, Guid? to = null) => new(item, wh, q, cost, to);
    private static readonly Guid I = Guid.NewGuid(), W = Guid.NewGuid(), W2 = Guid.NewGuid();
    private static readonly DateOnly D = new(2026, 6, 1);
    private static MovementDraft Mv(string kind, params MovementLineDraft[] l) => new(kind, D, "motivo", "manual", null, l);

    [Fact] public void Entrada_valida_requiere_costo() 
    {
        Assert.Empty(MovementValidator.Validate(Mv("receipt", L(I, W, 5, 2.5m))));
        Assert.NotEmpty(MovementValidator.Validate(Mv("receipt", L(I, W, 5))));
        Assert.NotEmpty(MovementValidator.Validate(Mv("receipt", L(I, W, 5, -1m))));
    }
    [Fact] public void Salida_no_admite_costo() 
    {
        Assert.Empty(MovementValidator.Validate(Mv("issue", L(I, W, 5))));
        Assert.NotEmpty(MovementValidator.Validate(Mv("issue", L(I, W, 5, 2m))));
    }
    [Fact] public void Cantidades_invalidas()
    {
        foreach (var q in new[] { 0m, -1m, 1.00001m })
            Assert.NotEmpty(MovementValidator.Validate(Mv("issue", L(I, W, q))));
    }
    [Fact] public void Traslado_exige_destino_distinto()
    {
        Assert.Empty(MovementValidator.Validate(Mv("transfer", L(I, W, 1, null, W2))));
        Assert.NotEmpty(MovementValidator.Validate(Mv("transfer", L(I, W, 1))));
        Assert.NotEmpty(MovementValidator.Validate(Mv("transfer", L(I, W, 1, null, W))));
        Assert.NotEmpty(MovementValidator.Validate(Mv("issue", L(I, W, 1, null, W2))));
    }
    [Fact] public void Ajuste_exige_motivo_y_tipo_valido()
    {
        Assert.NotEmpty(MovementValidator.Validate(Mv("adjustment_out", L(I, W, 1)) with { Reason = " " }));
        Assert.NotEmpty(MovementValidator.Validate(Mv("reversal", L(I, W, 1))));
        Assert.NotEmpty(MovementValidator.Validate(Mv("issue")));
    }
    [Fact] public void Fecha_futura_se_rechaza() =>
        Assert.NotEmpty(MovementValidator.Validate(Mv("issue", L(I, W, 1)) with { Date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)) }));
}

public class InventoryApiTests() : TenantApiTestBase("inv")
{
    private static MovementLineDraft L(Guid item, Guid wh, decimal q, decimal? cost = null, Guid? to = null) => new(item, wh, q, cost, to);
    private static readonly DateOnly D1 = new(2026, 6, 1), D2 = new(2026, 6, 10), D3 = new(2026, 6, 20);
    private Guid _item, _service, _wh1, _wh2;

    private async Task<Guid> NewItem(string code, string kind = "inventory")
    {
        var res = await Admin.PostAsJsonAsync("/api/masterdata/items", new SaveItemRequest(code, code, kind, "NIU", true, true, "taxed", 0m, "PEN", true, null));
        return (await res.Content.ReadFromJsonAsync<ItemDto>())!.Id;
    }
    private async Task<Guid> NewWh(string code) =>
        (await (await Admin.PostAsJsonAsync("/api/inventory/warehouses", new SaveWarehouseRequest(code, "Almacén " + code, true))).Content.ReadFromJsonAsync<WarehouseDto>())!.Id;

    private async Task Setup()
    {
        _item = await NewItem("ART-A"); _service = await NewItem("SERV-1", "service"); _wh1 = await NewWh("ALM1"); _wh2 = await NewWh("ALM2");
    }

    private Task<HttpResponseMessage> Post(string kind, DateOnly date, params MovementLineDraft[] lines) =>
        Admin.PostAsJsonAsync("/api/inventory/movements", new CreateMovementRequest(kind, date, kind.StartsWith("adjustment") ? "Conteo físico" : null, null, lines));

    private async Task<MovementDto> Ok(Task<HttpResponseMessage> t)
    {
        var res = await t;
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<MovementDto>())!;
    }

    private async Task<StockRow?> Stock(Guid item, Guid wh) => (await Admin.GetFromJsonAsync<StockRow[]>($"/api/inventory/stock?itemId={item}&warehouseId={wh}"))!.SingleOrDefault();

    [RequiresPostgresFact]
    public async Task Entradas_y_salidas_con_costo_promedio()
    {
        await Setup();
        var m1 = await Ok(Post("receipt", D1, L(_item, _wh1, 10, 5m)));
        Assert.Equal("MV-00000001", m1.Number);
        await Ok(Post("receipt", D1, L(_item, _wh1, 10, 7m)));
        var s = (await Stock(_item, _wh1))!;
        Assert.Equal((20m, 120m, 6m), (s.Quantity, s.Value, s.AverageCost));

        var issue = await Ok(Post("issue", D2, L(_item, _wh1, 5)));
        Assert.Equal((-5m, -30m, 6m), (issue.Lines[0].QuantityDelta, issue.Lines[0].ValueDelta, issue.Lines[0].UnitCost));
        s = (await Stock(_item, _wh1))!;
        Assert.Equal((15m, 90m), (s.Quantity, s.Value));
        Assert.Equal("ART-A", issue.Lines[0].ItemCode);
    }

    [RequiresPostgresFact]
    public async Task Stock_insuficiente_se_rechaza_sin_consumir_numero()
    {
        await Setup();
        await Ok(Post("receipt", D1, L(_item, _wh1, 3, 2m)));
        var res = await Post("issue", D2, L(_item, _wh1, 4));
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal(3m, (await Stock(_item, _wh1))!.Quantity);
        Assert.Equal("MV-00000002", (await Ok(Post("issue", D2, L(_item, _wh1, 1)))).Number);
    }

    [RequiresPostgresFact]
    public async Task Vaciar_el_almacen_deja_valor_cero()
    {
        await Setup();
        await Ok(Post("receipt", D1, L(_item, _wh1, 3, 3.333333m)));
        decimal total = 0;
        for (var i = 0; i < 3; i++) total += -(await Ok(Post("issue", D2, L(_item, _wh1, 1)))).Lines[0].ValueDelta;
        Assert.Equal(10.00m, total);
        Assert.Null(await Stock(_item, _wh1));      // sin existencias no aparece
    }

    [RequiresPostgresFact]
    public async Task Traslado_mueve_cantidad_y_valor()
    {
        await Setup();
        await Ok(Post("receipt", D1, L(_item, _wh1, 10, 4m)));
        await Ok(Post("receipt", D1, L(_item, _wh2, 10, 8m)));
        var t = await Ok(Post("transfer", D2, L(_item, _wh1, 5, null, _wh2)));
        Assert.Equal(2, t.Lines.Count);
        var a = (await Stock(_item, _wh1))!; var b = (await Stock(_item, _wh2))!;
        Assert.Equal((5m, 20m), (a.Quantity, a.Value));
        Assert.Equal((15m, 100m), (b.Quantity, b.Value));      // 80 + 5 × 4 = 100
        Assert.Equal(120m, a.Value + b.Value + 0m);            // el valor total se conserva
    }

    [RequiresPostgresFact]
    public async Task Ajustes_y_validaciones_de_api()
    {
        await Setup();
        await Ok(Post("adjustment_in", D1, L(_item, _wh1, 4, 2.5m)));
        await Ok(Post("adjustment_out", D2, L(_item, _wh1, 1)));
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/inventory/movements", new CreateMovementRequest("adjustment_out", D2, null, null, [L(_item, _wh1, 1)]))).StatusCode);   // sin motivo
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("receipt", D2, L(_service, _wh1, 1, 1m))).StatusCode);                    // servicio no inventariable
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("receipt", D2, L(Guid.NewGuid(), _wh1, 1, 1m))).StatusCode);              // artículo inexistente
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("receipt", D2, L(_item, Guid.NewGuid(), 1, 1m))).StatusCode);             // almacén inexistente
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("receipt", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), L(_item, _wh1, 1, 1m))).StatusCode);   // futura
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("receipt", D1, L(_item, _wh1, 1, null))).StatusCode);                      // sin costo
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("receipt", D1, L(_item, _wh1, 1.5m, 1m), L(_service, _wh1, 1, 1m))).StatusCode);
        await Admin.PutAsJsonAsync($"/api/inventory/warehouses/{_wh2}", new SaveWarehouseRequest("ALM2", "Almacén 2", false));
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("receipt", D2, L(_item, _wh2, 1, 1m))).StatusCode);                       // almacén inactivo
    }

    [RequiresPostgresFact]
    public async Task Kardex_es_cronologico_y_no_admite_fechas_anteriores()
    {
        await Setup();
        await Ok(Post("receipt", D2, L(_item, _wh1, 10, 5m)));
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("receipt", D1, L(_item, _wh1, 1, 5m))).StatusCode);   // anterior al último movimiento
        await Ok(Post("receipt", D2, L(_item, _wh1, 10, 7m)));                                                    // misma fecha: permitido
        await Ok(Post("issue", D3, L(_item, _wh1, 4)));

        var k = (await Admin.GetFromJsonAsync<KardexDto>($"/api/inventory/kardex?itemId={_item}&warehouseId={_wh1}&from=2026-06-01&to=2026-06-30"))!;
        Assert.Equal(3, k.Rows.Count);
        Assert.Equal([10m, 20m, 16m], k.Rows.Select(r => r.BalanceQuantity));
        Assert.Equal((16m, 96m), (k.ClosingQuantity, k.ClosingValue));
        Assert.Equal((4m, 24m), (k.Rows[2].QuantityOut, -k.Rows[2].ValueDelta));

        var later = (await Admin.GetFromJsonAsync<KardexDto>($"/api/inventory/kardex?itemId={_item}&warehouseId={_wh1}&from=2026-06-15&to=2026-06-30"))!;
        Assert.Equal((20m, 120m), (later.OpeningQuantity, later.OpeningValue));
        Assert.Single(later.Rows);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.GetAsync($"/api/inventory/kardex?itemId={_item}&warehouseId={_wh1}&from=2026-06-30&to=2026-06-01")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.GetAsync($"/api/inventory/kardex?itemId={_item}&warehouseId={Guid.NewGuid()}&from=2026-06-01&to=2026-06-30")).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Reversa_restaura_exactamente_y_solo_una_vez()
    {
        await Setup();
        await Ok(Post("receipt", D1, L(_item, _wh1, 10, 5m)));
        var issue = await Ok(Post("issue", D2, L(_item, _wh1, 4)));
        var rev = await Admin.PostAsJsonAsync($"/api/inventory/movements/{issue.Id}/reverse", new ReverseMovementRequest(D3, "Error de digitación"));
        Assert.Equal(HttpStatusCode.Created, rev.StatusCode);
        var r = (await rev.Content.ReadFromJsonAsync<MovementDto>())!;
        Assert.Equal(("reversal", issue.Id), (r.Kind, r.ReversesId));
        var s = (await Stock(_item, _wh1))!;
        Assert.Equal((10m, 50m), (s.Quantity, s.Value));
        Assert.True((await Admin.GetFromJsonAsync<MovementDto>($"/api/inventory/movements/{issue.Id}"))!.IsReversed);

        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/inventory/movements/{issue.Id}/reverse", new ReverseMovementRequest(null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/inventory/movements/{r.Id}/reverse", new ReverseMovementRequest(null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.PostAsJsonAsync($"/api/inventory/movements/{Guid.NewGuid()}/reverse", new ReverseMovementRequest(null, null))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task No_se_revierte_una_entrada_cuyo_stock_ya_se_consumio()
    {
        await Setup();
        var receipt = await Ok(Post("receipt", D1, L(_item, _wh1, 10, 5m)));
        await Ok(Post("issue", D2, L(_item, _wh1, 8)));
        var res = await Admin.PostAsJsonAsync($"/api/inventory/movements/{receipt.Id}/reverse", new ReverseMovementRequest(D3, null));
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal(2m, (await Stock(_item, _wh1))!.Quantity);
    }

    [RequiresPostgresFact]
    public async Task Salidas_concurrentes_nunca_dejan_stock_negativo()
    {
        await Setup();
        await Ok(Post("receipt", D1, L(_item, _wh1, 10, 2m)));
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Post("issue", D2, L(_item, _wh1, 1))));
        Assert.Equal(10, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(10, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Null(await Stock(_item, _wh1));
        var numbers = (await Admin.GetFromJsonAsync<MovementSummary[]>("/api/inventory/movements?take=100"))!.Select(m => m.Number).Order().ToList();
        Assert.Equal(Enumerable.Range(1, 11).Select(i => $"MV-{i:00000000}"), numbers);   // sin huecos aunque 10 se rechazaron
    }

    [RequiresPostgresFact]
    public async Task Base_de_datos_protege_el_kardex_y_los_saldos()
    {
        await Setup();
        var m = await Ok(Post("receipt", D1, L(_item, _wh1, 10, 5m)));
        await using var conn = new NpgsqlConnection(TenantConn);
        await conn.OpenAsync();
        foreach (var sql in new[] { "update inventory.ledger set qty_delta = 99", "delete from inventory.ledger", "update inventory.movements set reason = 'x'", "truncate inventory.ledger",
                                     "update inventory.balances set quantity = -1" })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        }
        Assert.NotNull(await Admin.GetFromJsonAsync<MovementDto>($"/api/inventory/movements/{m.Id}"));
    }

    [RequiresPostgresFact]
    public async Task Almacen_con_stock_no_se_desactiva_y_codigos_se_validan()
    {
        await Setup();
        await Ok(Post("receipt", D1, L(_item, _wh1, 1, 5m)));
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PutAsJsonAsync($"/api/inventory/warehouses/{_wh1}", new SaveWarehouseRequest("ALM1", "x", false))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync($"/api/inventory/warehouses/{_wh2}", new SaveWarehouseRequest("ALM2", "Otro nombre", false))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/inventory/warehouses", new SaveWarehouseRequest("ALM1", "dup", true))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/inventory/warehouses", new SaveWarehouseRequest("alm 3", "x", true))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task El_puerto_IInventoryPosting_devuelve_el_costo_de_cada_linea()
    {
        await Setup();
        await Ok(Post("receipt", D1, L(_item, _wh1, 10, 5m)));
        var posting = Factory.Services.GetRequiredService<IInventoryPosting>();
        await using var conn = new NpgsqlConnection(TenantConn);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var res = await posting.PostAsync(conn, tx, new(MovementKinds.Issue, D2, null, "sales.invoice", "F001-1", [L(_item, _wh1, 4)]), null);
        Assert.True(res.Ok, res.Error);
        Assert.Equal(-20m, res.Movement!.Lines[0].ValueDelta);       // costo de ventas = 4 × 5
        await tx.RollbackAsync();
        Assert.Equal(10m, (await Stock(_item, _wh1))!.Quantity);      // rollback: nada cambió
    }

    [RequiresPostgresFact]
    public async Task Permisos_y_auditoria()
    {
        await Setup();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync("/api/inventory/stock")).StatusCode);
        await Admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("lector", "Lector", [InventoryPermissions.Read]));
        await Admin.PostAsJsonAsync("/api/users", new CreateUserRequest("lectora", "Lectora", null, "Clave-Segura-67890", ["lector"]));
        var tok = (await (await Factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("inv", "lectora", "Clave-Segura-67890"))).Content.ReadFromJsonAsync<TokenResponse>())!;
        var reader = Factory.CreateClient();
        reader.DefaultRequestHeaders.Authorization = new("Bearer", tok.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/inventory/stock")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/inventory/movements", new CreateMovementRequest("receipt", D1, null, null, [L(_item, _wh1, 1, 1m)]))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/inventory/warehouses", new SaveWarehouseRequest("X", "x", true))).StatusCode);

        var m = await Ok(Post("receipt", D1, L(_item, _wh1, 1, 1m)));
        var audit = (await Admin.GetFromJsonAsync<AuditEntryDto[]>("/api/audit?action=inventory"))!;
        Assert.Contains(audit, a => a.Action == "inventory.post" && a.EntityId == m.Id.ToString());
    }
}
