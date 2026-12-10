using System.Net;
using System.Net.Http.Json;
using System.Text;
using NovaERP.Modules.Books;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.OseEmulator;

namespace NovaERP.Platform.IntegrationTests;

public class BooksTests() : PurchasingTestBase("books")
{
    private async Task<(BookFile File, string[][] Rows)> Generate(string book)
    {
        var response = await Admin.PostAsJsonAsync("/api/books/files", new BookRequest(book, Today.Year, Today.Month));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var file = await Read<BookFile>(response);
        var text = Encoding.Latin1.GetString(await Admin.GetByteArrayAsync($"/api/books/files/{file.Id}"));
        return (file, text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\0').Split('|')[..^1]).ToArray());
    }

    [RequiresPostgresFact]
    public async Task Diario_mayor_plan_y_registro_de_compras_salen_con_su_estructura()
    {
        await Prepare();
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/books/preview", new BookRequest("5.1", Today.Year, Today.Month))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/einvoicing/issuer", new IssuerDto("20100066603", "EMPRESA DE PRUEBA SAC", null, "Av. Uno 1"))).StatusCode);
        var order = await Confirmed(new PurchaseLineInput(Goods, Wh, 10m, 20m, 0m));
        await Receive(order.Id);
        var invoice = await Read<PurchaseInvoiceDto>(await Bill(order.Id));
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync($"/api/purchasing/invoices/{invoice.Id}/notes",
            new SupplierNoteRequest("discount", "FC01", "5", Today, null, null, null, [new SupplierNoteLineInput(1, null, 10m)]))).StatusCode);

        var period = $"{Today.Year:0000}{Today.Month:00}";
        var (journal, lines) = await Generate("5.1");
        Assert.Equal($"LE20100066603{period}0005010000" + "1111.TXT", journal.FileName);
        Assert.All(lines, f => Assert.Equal(21, f.Length));
        Assert.Equal(lines.Sum(f => decimal.Parse(f[17], System.Globalization.CultureInfo.InvariantCulture)), lines.Sum(f => decimal.Parse(f[18], System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Contains(lines, f => f[3] == "4212" && f[9] == "01" && f[8].Length == 11);

        var (_, ledger) = await Generate("6.1");
        Assert.Equal(lines.Length, ledger.Length);
        Assert.Equal(ledger.Select(f => f[3]).Order(StringComparer.Ordinal), ledger.Select(f => f[3]));

        var (_, chart) = await Generate("5.3");
        Assert.All(chart, f => Assert.Equal(8, f.Length));

        var (rce, purchases) = await Generate("rce");
        Assert.Equal($"LE20100066603{period}00080400021112.TXT", rce.FileName);
        Assert.All(purchases, f => Assert.Equal(37, f.Length));
        Assert.Equal(["200.00", "-10.00"], purchases.Select(f => f[14]).OrderDescending().ToArray());
        Assert.Equal("01", purchases.Single(f => f[6] == "07")[28]);

        // Lo presentado queda fijo.
        var submit = await Admin.PostAsJsonAsync($"/api/books/files/{journal.Id}/submit", new SubmitBookRequest("ABC-123"));
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/books/files", new BookRequest("5.1", Today.Year, Today.Month))).StatusCode);

        var (sales, empty) = await Generate("rvie");
        Assert.Empty(empty);
        Assert.EndsWith("021012.TXT", sales.FileName);
    }
}

public class SalesBookTests() : InvoicingTestBase("salesbook")
{
    private Task<HttpResponseMessage> Preview() => Admin.PostAsJsonAsync("/api/books/preview", new BookRequest("rvie", D.Year, D.Month));

    [RequiresPostgresFact]
    public async Task Registro_de_ventas_excluye_rechazados_revertidos_y_espera_las_respuestas()
    {
        await Prepare();
        // El kardex es cronológico: primero las ventas con fecha D y después lo que mueve stock hoy.
        var ok = await Issue(await ConfirmedOrder(2));
        Ose.InjectNext(new Fault.Reject("EMU-900", "Rechazo de prueba"));
        var rejected = await Issue(await ConfirmedOrder());
        Ose.InjectNext(new Fault.Unavailable());
        var unanswered = await Issue(await ConfirmedOrder());
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync($"/api/sales/invoices/{ok.Id}/credit-notes",
            new NoteRequest("F001", "07", "Devuelve una", D, [new NoteLineInput(1, 1m, null, null, null)]))).StatusCode);

        var blocked = (await (await Preview()).Content.ReadFromJsonAsync<BookPreview>())!;
        Assert.Contains(blocked.Blockers, b => b.Contains("rechazado"));
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync("/api/books/files", new BookRequest("rvie", D.Year, D.Month))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/sales/invoices/{rejected.Id}/revert-rejected", null)).StatusCode);

        Assert.Contains((await (await Preview()).Content.ReadFromJsonAsync<BookPreview>())!.Blockers, x => x.Contains("respuesta"));
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync($"/api/einvoicing/documents/{unanswered.Electronic!.DocumentId}/send", null)).StatusCode);

        var response = await Admin.PostAsJsonAsync("/api/books/files", new BookRequest("rvie", D.Year, D.Month));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var file = (await response.Content.ReadFromJsonAsync<BookFile>())!;
        var rows = Encoding.Latin1.GetString(await Admin.GetByteArrayAsync($"/api/books/files/{file.Id}"))
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('|')[..^1]).ToArray();
        Assert.All(rows, f => Assert.Equal(33, f.Length));
        Assert.Equal(3, rows.Length);                                                  // la rechazada y revertida no se anota
        var invoice = rows.Single(f => f[6] == "01" && f[8] == "00000001");
        var note = rows.Single(f => f[6] == "07");
        Assert.Equal(("200.00", "36.00", "236.00"), (invoice[14], invoice[16], invoice[25]));
        Assert.Equal(("-100.00", "0.00", "-118.00", "01", "00000001"), (note[14], note[15], note[25], note[29], note[31]));
    }
}
