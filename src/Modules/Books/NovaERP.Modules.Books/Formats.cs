using System.Globalization;
using System.Text;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;

namespace NovaERP.Modules.Books;

/// <summary>
/// Estructuras de los archivos de texto (ver docs/contabilidad/libros-electronicos.md). Cada campo termina en '|'.
/// Se escriben en Windows-1252 con fin de línea CRLF; SUNAT no lo fija en la estructura: validar con el programa PLE.
/// </summary>
internal static class Formats
{
    private static readonly Encoding Windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    public static byte[] Encode(IEnumerable<string[]> rows)
    {
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            foreach (var field in row) sb.Append(field).Append('|');
            sb.Append("\r\n");
        }
        return Windows1252.GetBytes(sb.ToString());
    }

    public static IEnumerable<string[]> Decode(byte[] content) =>
        Windows1252.GetString(content).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('|')[..^1]);

    /// <summary>Texto sin los caracteres que el formato prohíbe.</summary>
    public static string Text(string? value, int max)
    {
        var clean = new string((value ?? "").Select(ch => ch is '|' or '/' or '\\' || char.IsControl(ch) ? ' ' : ch).ToArray()).Trim();
        return clean.Length <= max ? clean : clean[..max].TrimEnd();
    }

    private static string Amount(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Date(DateOnly? d) => d?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "";

    public static string PleName(string ruc, int year, int month, string bookCode, bool hasRows) =>
        $"LE{ruc}{year:0000}{month:00}00{bookCode}001{(hasRows ? 1 : 0)}11.TXT";

    /// <summary>Reemplazo de la propuesta SIRE: código de libro, 02 y el indicador final 2.</summary>
    public static string SireName(string ruc, int year, int month, string bookCode, bool hasRows) =>
        $"LE{ruc}{year:0000}{month:00}00{bookCode}021{(hasRows ? 1 : 0)}12.TXT";

    /// <summary>Libro Diario 5.1; el Mayor 6.1 tiene los mismos campos, ordenados por cuenta.</summary>
    public static string[] Journal(BookJournalLine l, int year, int month)
    {
        var prefix = l.Kind == "opening" ? "A" : l.Kind == "closing" ? "C" : "M";
        return
        [
            $"{year:0000}{month:00}00", Text(l.EntryNumber, 40), $"{prefix}{l.LineNo}", l.AccountCode, "", "", "PEN",
            Text(l.PartyDocNumber is null ? "" : l.PartyDocType, 1), Text(l.PartyDocNumber, 15),
            Text(l.DocType ?? "00", 2), Text(l.Series, 20), Text(l.Number ?? l.EntryNumber, 20),
            Date(l.EntryDate), Date(l.DueDate), Date(l.IssueDate ?? l.EntryDate),
            Text(string.IsNullOrWhiteSpace(l.Description) ? l.EntryDescription : l.Description, 200), "",
            Amount(l.Debit), Amount(l.Credit), "", "1",
        ];
    }

    public static string[] Account(BookAccount a, int year, int month, string chartCode) =>
        [$"{year:0000}{month:00}{DateTime.DaysInMonth(year, month):00}", a.Code, Text(a.Name, 100), chartCode, "", "", "", "1"];

    /// <summary>Registro de ventas (RVIE), campos propios 1 a 33.</summary>
    public static string[] Sale(RegisterDocument d, string ruc, string legalName, int year, int month)
    {
        var sign = d.DocType == "07" ? -1m : 1m;
        decimal V(decimal v) => d.Voided ? 0 : sign * v;
        // Una nota de crédito sobre un comprobante de un periodo anterior va en las columnas de descuento.
        var earlier = d.DocType == "07" && d.ModifiedIssueDate is { } m && (m.Year, m.Month) != (d.IssueDate.Year, d.IssueDate.Month);
        return
        [
            ruc, Text(legalName, 1500), $"{year:0000}{month:00}", "", Date(d.IssueDate), d.DocType == "14" ? Date(d.DueDate) : "", d.DocType,
            Text(d.Series, 20), Text(d.Number, 20), "", Text(d.PartyDocType, 1), Text(d.PartyDocNumber, 15), Text(d.PartyName, 1500),
            "0.00", Amount(earlier ? 0 : V(d.Taxable)), Amount(earlier ? V(d.Taxable) : 0), Amount(earlier ? 0 : V(d.Igv)), Amount(earlier ? V(d.Igv) : 0),
            Amount(V(d.Exempt)), Amount(V(d.Unaffected)), "0.00", "0.00", "0.00", "0.00", "0.00", Amount(V(d.Total)), d.Currency, Rate(d),
            Date(d.ModifiedIssueDate), d.ModifiedDocType ?? "", Text(d.ModifiedSeries, 20), Text(d.ModifiedNumber, 20), "",
        ];
    }

    /// <summary>Registro de compras (RCE), campos propios 1 a 37. Todo el crédito se declara con destino gravado.</summary>
    public static string[] Purchase(RegisterDocument d, string ruc, string legalName, int year, int month)
    {
        var sign = d.DocType == "07" ? -1m : 1m;
        return
        [
            ruc, Text(legalName, 1500), $"{year:0000}{month:00}", "", Date(d.IssueDate), d.DocType == "14" ? Date(d.DueDate) : "", d.DocType,
            Text(d.Series, 20), d.DocType == "50" ? d.IssueDate.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) : "", Text(d.Number, 20), "", Text(d.PartyDocType, 1), Text(d.PartyDocNumber, 15), Text(d.PartyName, 1500),
            Amount(sign * d.Taxable), Amount(sign * d.Igv), "0.00", "0.00", "0.00", "0.00", Amount(sign * (d.Exempt + d.Unaffected)), "0.00", "0.00", "0.00",
            Amount(sign * d.Total), d.Currency, Rate(d), Date(d.ModifiedIssueDate), d.ModifiedDocType ?? "", Text(d.ModifiedSeries, 20), "", Text(d.ModifiedNumber, 20),
            "", "", "", "", "",
        ];
    }

    private static string Rate(RegisterDocument d) => d.Currency == "PEN" ? "" : d.ExchangeRate.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
}
