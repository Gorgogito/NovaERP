using System.Xml.Linq;
using NovaERP.Modules.EInvoicing.Contracts;

namespace NovaERP.Modules.EInvoicing;

/// <summary>Interpreta la constancia de recepción (ApplicationResponse). 0 = aceptado, según los ejemplos del manual de SUNAT (docs/09).</summary>
public static class CdrReader
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static ReceiptInfo? Parse(byte[] receiptZip)
    {
        var (_, xml, error) = Packaging.UnzipSingle(receiptZip);
        if (error is not null) return null;
        try
        {
            var doc = XDocument.Load(new MemoryStream(xml));
            var resp = doc.Descendants(Cac + "DocumentResponse").FirstOrDefault()?.Element(Cac + "Response");
            if (resp is null) return null;
            var code = resp.Element(Cbc + "ResponseCode")?.Value ?? "";
            var env = doc.Descendants(Cbc + "Note").FirstOrDefault(n => n.Attribute("languageLocaleID")?.Value == "AMBIENTE")?.Value;
            return new(code == "0", code, resp.Element(Cbc + "Description")?.Value ?? "", resp.Element(Cbc + "ReferenceID")?.Value ?? "", env);
        }
        catch (System.Xml.XmlException) { return null; }
    }
}
