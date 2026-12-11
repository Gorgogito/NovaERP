using System.Globalization;
using Npgsql;
using NovaERP.Modules.Inventory.Contracts;

namespace NovaERP.Modules.Books;

/// <summary>
/// Inventario permanente: 12.1 (unidades físicas) y 13.1 (valorizado, costo promedio), por establecimiento y artículo.
/// Estructura en docs/contabilidad/libros-electronicos.md, sección 7.
/// </summary>
internal static class InventoryBooks
{
    /// <summary>Unidad de medida del maestro (UN/ECE Rec. 20) a la tabla 6 de SUNAT.</summary>
    private static readonly Dictionary<string, string> Units = new() { ["KGM"] = "01", ["NIU"] = "07", ["LTR"] = "08", ["BX"] = "12", ["MTR"] = "15" };

    public static async Task<List<string[]>> RowsAsync(NpgsqlConnection c, Sources src, int year, int month, bool valued, string catalog,
        List<string> warnings, List<string> blockers, CancellationToken ct)
    {
        var ledger = await src.Stock.LedgerAsync(c, year, month, ct);
        var movements = ledger.Rows.Select(r => r.MovementId).Concat(ledger.Rows.Where(r => r.ReversesId is not null).Select(r => r.ReversesId!.Value)).Distinct().ToArray();
        var documents = new Dictionary<Guid, StockDocument>();
        foreach (var source in src.StockDocuments)
            foreach (var d in await source.DocumentsAsync(c, movements, ct)) documents.TryAdd(d.MovementId, d);
        var reversals = await src.Accounting.ReversalNumbersAsync(c, documents.Values.Select(d => d.EntryNumber).OfType<string>().Distinct().ToArray(), ct);
        var items = await src.Items.FindAsync(c, ledger.Rows.Select(r => r.ItemId).Concat(ledger.Openings.Select(o => o.ItemId)).Distinct(), ct);

        var period = $"{year:0000}{month:00}00";
        var rows = new List<string[]>();
        var undocumented = 0;
        var unmapped = new HashSet<string>();
        var rounded = false;
        string N(decimal v, string format) => v.ToString(format, CultureInfo.InvariantCulture);

        string[] Line(string cuo, string correlative, string establishment, Guid itemId, DateOnly date, string type, string series, string number, string operation,
            decimal quantity, decimal value, decimal unitCost, decimal balanceQuantity, decimal balanceValue)
        {
            var item = items[itemId];
            var unit = Units.GetValueOrDefault(item.UomCode) ?? "99";
            if (unit == "99") unmapped.Add(item.UomCode);
            var fields = new List<string>
            {
                period, Formats.Text(cuo, 40), correlative, establishment, catalog, item.ExistenceType, Formats.Text(item.Code, 24), "", "",
                date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), type, Formats.Text(series, 20), Formats.Text(number, 20), operation, Formats.Text(item.Name, 80), unit,
            };
            if (!valued)
            {
                rounded |= decimal.Round(quantity, 2) != quantity;
                fields.AddRange([N(quantity > 0 ? quantity : 0, "0.00"), N(quantity < 0 ? quantity : 0, "0.00"), "1"]);
            }
            else
            {
                var entry = quantity > 0 || (quantity == 0 && value > 0);
                string[] Block(bool applies) => applies ? [N(quantity, "0.00000000"), N(quantity == 0 ? 0 : unitCost, "0.00000000"), N(value, "0.00")] : ["0.00000000", "0.00000000", "0.00"];
                fields.Add("1");                                                            // tabla 14: promedio ponderado
                fields.AddRange(Block(entry));
                fields.AddRange(Block(!entry));
                fields.AddRange([N(balanceQuantity, "0.00000000"), N(balanceQuantity == 0 ? 0 : balanceValue / balanceQuantity, "0.00000000"), N(balanceValue, "0.00"), "1"]);
            }
            return [.. fields];
        }

        var balances = ledger.Openings.ToDictionary(o => (o.ItemId, o.Establishment), o => (o.Quantity, o.Value));
        var first = new DateOnly(year, month, 1);
        var n = 0;
        foreach (var o in ledger.Openings.OrderBy(o => o.Establishment).ThenBy(o => items[o.ItemId].Code, StringComparer.Ordinal))
        {
            n++;
            rows.Add(Line($"SALDO{n}", $"M{n}", o.Establishment, o.ItemId, first, "00", "0", "0", "16", o.Quantity, o.Value,
                o.Quantity == 0 ? 0 : o.Value / o.Quantity, o.Quantity, o.Value));
        }

        foreach (var r in ledger.Rows.OrderBy(r => r.Establishment).ThenBy(r => items[r.ItemId].Code, StringComparer.Ordinal).ThenBy(r => r.Date).ThenBy(r => r.Id))
        {
            var balance = balances.GetValueOrDefault((r.ItemId, r.Establishment));
            balance = (balance.Item1 + r.Quantity, balance.Item2 + r.Value);
            balances[(r.ItemId, r.Establishment)] = balance;
            if (!valued && r.Quantity == 0) continue;                                        // un ajuste de valor no mueve unidades

            var (type, series, number, operation, cuo) = ("00", "0", r.MovementNumber, r.Kind == MovementKinds.Transfer ? "11" : "99", r.MovementNumber);
            if (documents.TryGetValue(r.MovementId, out var doc))
                (type, series, number, operation, cuo) = (doc.DocType, doc.Series, doc.Number, doc.Operation, doc.EntryNumber ?? r.MovementNumber);
            else if (r.ReversesId is { } original && documents.TryGetValue(original, out var reversed))
                (type, series, number, operation, cuo) = (reversed.DocType, reversed.Series, reversed.Number,
                    reversed.Operation switch { "02" => "06", "01" => "05", "06" => "02", "05" => "01", _ => "99" },
                    reversed.EntryNumber is { } e && reversals.TryGetValue(e, out var back) ? back : r.MovementNumber);
            if (type == "00" && operation is "01" or "02" or "05" or "06") undocumented++;
            rows.Add(Line(cuo, $"M{r.Id}", r.Establishment, r.ItemId, r.Date, type, series, number, operation, r.Quantity, r.Value, r.UnitCost, balance.Item1, balance.Item2));
        }

        foreach (var item in items.Values.Where(i => i.Code.Length > 24)) blockers.Add($"El código {item.Code} supera los 24 caracteres que admite el libro.");
        if (undocumented > 0) warnings.Add($"{undocumented} línea(s) de compra o venta no tienen comprobante (tipo 00): registre la factura o la guía.");
        if (unmapped.Count > 0) warnings.Add($"Unidades sin equivalencia en la tabla 6 (van como 99): {string.Join(", ", unmapped)}.");
        if (rounded) warnings.Add("Hay cantidades con más de 2 decimales: el 12.1 las redondea.");
        if (rows.Count > 0) warnings.Add("No se informa el código UNSPSC/GTIN de las existencias: confirme con su contador si le es exigible.");
        return rows;
    }
}
