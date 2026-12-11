using System.Net;
using System.Net.Http.Json;
using NovaERP.BuildingBlocks.Persistence;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Sales.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class ListPagingTests() : TenantApiTestBase("paging")
{
    private static readonly DateOnly D = new(2026, 12, 5);

    private async Task<Guid> Customer(string name, string ruc)
    {
        var res = await Admin.PostAsJsonAsync("/api/masterdata/partners", new SavePartnerRequest(true, false, "6", ruc, name, null, null, null, null, 30, 0m, "PEN", true, null));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<PartnerDto>())!.Id;
    }

    private async Task<(OrderSummary[] Rows, int Total)> Orders(string query)
    {
        var res = await Admin.GetAsync("/api/sales/orders?" + query);
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        return ((await res.Content.ReadFromJsonAsync<OrderSummary[]>())!, int.Parse(res.Headers.GetValues(ListPage.TotalHeader).Single()));
    }

    [RequiresPostgresFact]
    public async Task La_busqueda_el_orden_y_las_paginas_alcanzan_todos_los_documentos()
    {
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/sales/setup/apply-defaults", null)).StatusCode);
        var item = await Admin.PostAsJsonAsync("/api/masterdata/items", new Modules.MasterData.Contracts.SaveItemRequest("SERV-1", "Servicio", "service", "NIU", true, true, "taxed", 10m, "PEN", true, null));
        var itemId = (await item.Content.ReadFromJsonAsync<ItemDto>())!.Id;
        var first = await Customer("Antigua SAC", "20100070970");
        var other = await Customer("Nueva_Era EIRL", "20131312955");

        var numbers = new List<string>();
        foreach (var (customer, price) in new[] { (first, 500m), (other, 100m), (other, 300m), (other, 200m), (other, 400m) })
        {
            var res = await Admin.PostAsJsonAsync("/api/sales/orders", new SaveOrderRequest("order", customer, D, null, null, [new OrderLineInput(itemId, null, 1, price, 0)]));
            Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
            numbers.Add((await res.Content.ReadFromJsonAsync<OrderDto>())!.Number);
        }

        // Las páginas se reparten sin repetir ni saltar, las más recientes primero.
        var page1 = await Orders("take=2");
        var page2 = await Orders("take=2&page=2");
        var page3 = await Orders("take=2&page=3");
        Assert.All(new[] { page1, page2, page3 }, p => Assert.Equal(5, p.Total));
        Assert.Equal(Enumerable.Reverse(numbers), page1.Rows.Concat(page2.Rows).Concat(page3.Rows).Select(o => o.Number));
        Assert.Empty((await Orders("take=2&page=4")).Rows);

        // Se encuentra un documento que no cabe en la primera página: por nombre, RUC, número y fecha.
        foreach (var text in new[] { "antigua", "20100070970", numbers[0], "590" })
            Assert.Equal(numbers[0], Assert.Single((await Orders($"take=2&q={Uri.EscapeDataString(text)}")).Rows).Number);
        Assert.Equal(5, (await Orders("q=05/12/2026")).Total);
        // Los comodines se buscan como texto.
        Assert.Equal(4, (await Orders("q=_")).Total);
        Assert.Equal(0, (await Orders("q=%25")).Total);

        var byTotal = (await Orders("sort=total&dir=desc&take=3")).Rows.Select(o => o.Total).ToList();
        Assert.Equal([590m, 472m, 354m], byTotal);
        // Una clave de orden desconocida no llega a la consulta.
        Assert.Equal(numbers[^1], (await Orders("sort=total;drop table sales.orders&take=1")).Rows[0].Number);
        Assert.Equal(5, (await Orders("status=draft")).Total);
        Assert.Equal(0, (await Orders("status=confirmed")).Total);
    }

    [RequiresPostgresFact]
    public async Task Todas_las_listas_admiten_busqueda_y_cada_columna_de_orden()
    {
        (string Path, string[] Sorts)[] lists =
        [
            ("/api/sales/orders?", ["number", "type", "partner", "date", "status", "total"]),
            ("/api/sales/invoices?", ["number", "type", "partner", "date", "total"]),
            ("/api/purchasing/orders?", ["number", "partner", "date", "status", "total"]),
            ("/api/purchasing/invoices?", ["number", "type", "partner", "date", "due", "status", "total"]),
            ("/api/purchasing/expenses?", ["number", "type", "partner", "date", "account", "total", "withholding", "status"]),
            ("/api/inventory/movements?kind=receipt&", ["number", "date", "kind", "reason", "status"]),
            ("/api/treasury/payments?kind=receivable&", ["number", "date", "partner", "account", "amount", "entry", "reconciled"]),
        ];
        foreach (var (path, sorts) in lists)
            foreach (var sort in sorts.Append(""))
            {
                var res = await Admin.GetAsync($"{path}q=abc&page=2&sort={sort}&dir=desc");
                Assert.True(res.IsSuccessStatusCode, $"{path} ({sort}): {await res.Content.ReadAsStringAsync()}");
                Assert.Equal("0", res.Headers.GetValues(ListPage.TotalHeader).Single());
            }
    }
}
