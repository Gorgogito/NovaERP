using System.Text.RegularExpressions;

namespace NovaERP.Modules.EInvoicing;

/// <summary>Nombre de archivo XML/ZIP de un comprobante: RUC-TT-SSSS-CCCCCCCC (manual del programador de SUNAT, docs/09).</summary>
public static partial class FileNames
{
    [GeneratedRegex(@"^(\d{11})-(01|03|07|08|20|40)-([A-Z0-9]{4})-(\d{1,8})$")] private static partial Regex Pattern();

    public static string Base(string ruc, string typeCode, string series, long number) => $"{ruc}-{typeCode}-{series}-{number:00000000}";
    public static string Xml(string baseName) => baseName + ".xml";
    public static string Zip(string baseName) => baseName + ".zip";
    public static string ReceiptZip(string baseName) => "R-" + baseName + ".zip";

    public sealed record Parts(string Ruc, string TypeCode, string Series, long Number);

    [GeneratedRegex(@"^(\d{11})-(RC|RA|RR)-(\d{8})-(\d{1,5})$")] private static partial Regex BatchPattern();

    public sealed record BatchParts(string Ruc, string Kind, string Date, int Seq);

    /// <summary>Nombre de un resumen diario (RC), comunicación de baja (RA) o resumen de reversiones (RR).</summary>
    public static BatchParts? ParseBatch(string baseName)
    {
        var m = BatchPattern().Match(baseName);
        return m.Success ? new(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, int.Parse(m.Groups[4].Value)) : null;
    }

    /// <summary>Interpreta un nombre sin extensión; null si no cumple el formato.</summary>
    public static Parts? Parse(string baseName)
    {
        var m = Pattern().Match(baseName);
        return m.Success ? new(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, long.Parse(m.Groups[4].Value)) : null;
    }
}
