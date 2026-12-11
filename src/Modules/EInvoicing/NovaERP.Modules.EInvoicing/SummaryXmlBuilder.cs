using System.Globalization;
using System.Xml.Linq;
using NovaERP.Modules.EInvoicing.Contracts;

namespace NovaERP.Modules.EInvoicing;

/// <summary>Datos de un comprobante que viajan en el resumen diario (se guardan al generarlo).</summary>
public sealed record SummaryData(string CustomerDocType, string CustomerDocNumber, string Currency, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total,
    string? RefDocTypeCode = null, string? RefNumber = null, decimal IgvRate = 0.18m, PerceptionData? Perception = null);

/// <summary>Línea del resumen: Condition según el catálogo 19 (1 adicionar, 3 anulado).</summary>
public sealed record SummaryLine(string DocTypeCode, string Number, int Condition, SummaryData Data);

public sealed record VoidedLine(string DocTypeCode, string Series, long Number, string Reason);

/// <summary>
/// XML del resumen diario de boletas y notas (RC) y de la comunicación de baja (RA). La estructura sigue las guías y anexos de SUNAT leídos
/// (docs/09); SUNAT no publica XSD accesibles para estos documentos y las versiones (CustomizationID) están sin verificar.
/// </summary>
public static class SummaryXmlBuilder
{
    public static readonly XNamespace Summary = "urn:sunat:names:specification:ubl:peru:schema:xsd:SummaryDocuments-1";
    public static readonly XNamespace Voided = "urn:sunat:names:specification:ubl:peru:schema:xsd:VoidedDocuments-1";
    public static readonly XNamespace Sac = "urn:sunat:names:specification:ubl:peru:schema:xsd:SunatAggregateComponents-1";
    private static readonly XNamespace Cac = UblInvoiceBuilder.Cac, Cbc = UblInvoiceBuilder.Cbc, Ext = UblInvoiceBuilder.Ext, Ds = UblInvoiceBuilder.Ds;

    public const int MaxLines = 500;

    public static string Code(string kind, DateOnly issueDate, int seq) =>
        $"{kind switch { BatchKinds.Summary => "RC", BatchKinds.Reversal => "RR", _ => "RA" }}-{issueDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{seq}";

    private static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string N(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);
    private static XElement Amount(XName name, decimal v, string cur) => new(name, new XAttribute("currencyID", cur), N(v));

    private static XElement Root(XName name, string customization, string id, DateOnly referenceDate, DateOnly issueDate, EInvoiceParty issuer) => new(name,
        new XAttribute(XNamespace.Xmlns + "cac", Cac), new XAttribute(XNamespace.Xmlns + "cbc", Cbc), new XAttribute(XNamespace.Xmlns + "ext", Ext),
        new XAttribute(XNamespace.Xmlns + "ds", Ds), new XAttribute(XNamespace.Xmlns + "sac", Sac),
        new XElement(Ext + "UBLExtensions", new XElement(Ext + "UBLExtension", new XElement(Ext + "ExtensionContent"))),
        new XElement(Cbc + "UBLVersionID", "2.0"),
        new XElement(Cbc + "CustomizationID", customization),
        new XElement(Cbc + "ID", id),
        new XElement(Cbc + "ReferenceDate", Date(referenceDate)),
        new XElement(Cbc + "IssueDate", Date(issueDate)),
        new XElement(Cac + "Signature",
            new XElement(Cbc + "ID", UblInvoiceBuilder.SignatureId),
            new XElement(Cac + "SignatoryParty",
                new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", issuer.DocNumber)),
                new XElement(Cac + "PartyName", new XElement(Cbc + "Name", issuer.Name))),
            new XElement(Cac + "DigitalSignatureAttachment", new XElement(Cac + "ExternalReference", new XElement(Cbc + "URI", "#" + UblInvoiceBuilder.SignatureId)))),
        new XElement(Cac + "AccountingSupplierParty",
            new XElement(Cbc + "CustomerAssignedAccountID", issuer.DocNumber),
            new XElement(Cbc + "AdditionalAccountID", issuer.DocType),
            new XElement(Cac + "Party", new XElement(Cac + "PartyLegalEntity", new XElement(Cbc + "RegistrationName", issuer.Name)))));

    public static XDocument VoidedDocuments(string id, DateOnly referenceDate, DateOnly issueDate, EInvoiceParty issuer, IReadOnlyList<VoidedLine> lines)
    {
        var root = Root(Voided + "VoidedDocuments", "1.0", id, referenceDate, issueDate, issuer);
        for (var i = 0; i < lines.Count; i++)
            root.Add(new XElement(Sac + "VoidedDocumentsLine",
                new XElement(Cbc + "LineID", i + 1),
                new XElement(Cbc + "DocumentTypeCode", lines[i].DocTypeCode),
                new XElement(Sac + "DocumentSerialID", lines[i].Series),
                new XElement(Sac + "DocumentNumberID", lines[i].Number.ToString(CultureInfo.InvariantCulture)),
                new XElement(Sac + "VoidReasonDescription", lines[i].Reason)));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    public static XDocument DailySummary(string id, DateOnly referenceDate, DateOnly issueDate, EInvoiceParty issuer, IReadOnlyList<SummaryLine> lines)
    {
        var root = Root(Summary + "SummaryDocuments", "1.1", id, referenceDate, issueDate, issuer);
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i]; var d = l.Data;
            var line = new XElement(Sac + "SummaryDocumentsLine",
                new XElement(Cbc + "LineID", i + 1),
                new XElement(Cbc + "DocumentTypeCode", l.DocTypeCode),
                new XElement(Cbc + "ID", l.Number),
                new XElement(Cac + "AccountingCustomerParty",
                    new XElement(Cbc + "CustomerAssignedAccountID", d.CustomerDocNumber),
                    new XElement(Cbc + "AdditionalAccountID", d.CustomerDocType)));
            if (d.RefNumber is not null)
                line.Add(new XElement(Cac + "BillingReference", new XElement(Cac + "InvoiceDocumentReference",
                    new XElement(Cbc + "ID", d.RefNumber), new XElement(Cbc + "DocumentTypeCode", d.RefDocTypeCode))));
            if (d.Perception is { } per)
                line.Add(new XElement(Sac + "SUNATPerceptionSummaryDocumentReference",
                    new XElement(Sac + "SUNATPerceptionSystemCode", per.Regime),
                    new XElement(Sac + "SUNATPerceptionPercent", N(per.Rate * 100m)),
                    Amount(Cbc + "TotalInvoiceAmount", per.Amount, "PEN"),
                    Amount(Sac + "SUNATTotalCashed", d.Total + per.Amount, "PEN"),
                    Amount(Cbc + "TaxableAmount", per.Base, "PEN")));
            line.Add(new XElement(Cac + "Status", new XElement(Cbc + "ConditionCode", l.Condition)),
                Amount(Sac + "TotalAmount", d.Total, d.Currency));
            foreach (var (amount, code) in new[] { (d.Taxable, "01"), (d.Exempt, "02"), (d.Unaffected, "03") })
                if (amount > 0) line.Add(new XElement(Sac + "BillingPayment", Amount(Cbc + "PaidAmount", amount, d.Currency), new XElement(Cbc + "InstructionID", code)));
            line.Add(new XElement(Cac + "TaxTotal", Amount(Cbc + "TaxAmount", d.Igv, d.Currency),
                new XElement(Cac + "TaxSubtotal", Amount(Cbc + "TaxAmount", d.Igv, d.Currency),
                    new XElement(Cac + "TaxCategory", new XElement(Cbc + "Percent", N(d.IgvRate * 100m)), new XElement(Cac + "TaxScheme",
                        new XElement(Cbc + "ID", "1000"), new XElement(Cbc + "Name", "IGV"), new XElement(Cbc + "TaxTypeCode", "VAT"))))));
            root.Add(line);
        }
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }
}
