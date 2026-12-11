using System.Net;
using System.Net.Http.Json;
using System.Text;
using NovaERP.Modules.Books;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.Purchasing.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class InventoryBookTests() : PurchasingTestBase("stockbook")
{
    private async Task<List<string[]>> Generate(string book, DateOnly period, bool submit = false)
    {
        var res = await Admin.PostAsJsonAsync("/api/books/files", new BookRequest(book, period.Year, period.Month));
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        var file = (await res.Content.ReadFromJsonAsync<BookFile>())!;
        if (submit) Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsJsonAsync($"/api/books/files/{file.Id}/submit", new SubmitBookRequest("CONST-1"))).StatusCode);
        var text = Encoding.Latin1.GetString(await Admin.GetByteArrayAsync($"/api/books/files/{file.Id}"));
        return text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('|')[..^1]).ToList();
    }

    [RequiresPostgresFact]
    public async Task Libros_de_inventario_y_anotacion_tardia_con_estado_8()
    {
        await Prepare();
        Assert.True((await Admin.PutAsJsonAsync("/api/einvoicing/issuer", new { ruc = "20131312955", legalName = "Empresa SAC", tradeName = (string?)null, address = "Lima", detractionAccount = (string?)null })).IsSuccessStatusCode);
        var lastMonth = new DateOnly(Today.Year, Today.Month, 1).AddDays(-1);
        Assert.True((await Admin.PostAsJsonAsync("/api/inventory/movements", new CreateMovementRequest("receipt", lastMonth, "Saldo", null,
            [new MovementLineDraft(Goods, Wh, 4, 50m)]))).IsSuccessStatusCode);
        var order = await Confirmed(new PurchaseLineInput(Goods, Wh, 10, 100m, 0));
        await Read<PurchaseOrderDto>(await Receive(order.Id));
        await Read<object>(await Bill(order.Id));

        var units = await Generate("12.1", Today);
        Assert.Equal(2, units.Count);
        Assert.All(units, r => Assert.Equal(19, r.Length));
        Assert.Equal(("0000", "01", "MERC-1", "00", "16", "07", "4.00"), (units[0][3], units[0][5], units[0][6], units[0][10], units[0][13], units[0][15], units[0][16]));
        Assert.Equal(("01", "F001", "123", "02", "10.00", "0.00", "1"), (units[1][10], units[1][11], units[1][12], units[1][13], units[1][16], units[1][17], units[1][18]));

        var valued = await Generate("13.1", Today);
        Assert.All(valued, r => Assert.Equal(27, r.Length));
        Assert.Equal(("10.00000000", "100.00000000", "1000.00", "14.00000000", "1200.00"), (valued[1][17], valued[1][18], valued[1][19], valued[1][23], valued[1][25]));

        // Se presenta el mes anterior; luego aparece un movimiento con fecha de ese mes.
        Assert.Single(await Generate("12.1", lastMonth, submit: true));
        // El kardex es cronológico por almacén: la anotación tardía llega por otro almacén del mismo establecimiento.
        var second = (await Read<WarehouseDto>(await Admin.PostAsJsonAsync("/api/inventory/warehouses", new SaveWarehouseRequest("ALM2", "Almacén 2", true)))).Id;
        Assert.True((await Admin.PostAsJsonAsync("/api/inventory/movements", new CreateMovementRequest("adjustment_in", lastMonth, "Sobrante", null,
            [new MovementLineDraft(Goods, second, 2, 50m)]))).IsSuccessStatusCode);
        var current = await Generate("12.1", Today);
        var late = Assert.Single(current, r => r[18] == "8");
        Assert.Equal(($"{Today.Year:0000}{Today.Month:00}00", "2.00"), (late[0], late[16]));
        Assert.Equal("6.00", current[0][16]);
    }
}
