using System.Globalization;
using System.Xml.Linq;
using NovaERP.Modules.EInvoicing.Contracts;

namespace NovaERP.Modules.EInvoicing;

/// <summary>
/// XML de los comprobantes de retención (20) y de percepción (40) según las hojas «Retenciones1_0» y «Percepciones1_0» de las reglas de validación
/// de SUNAT. SUNAT no distribuye XSD accesibles de estos documentos: el orden de los elementos sigue sus guías y falta homologarlo.
/// </summary>
public static class WithholdingXmlBuilder
{
    public static readonly XNamespace Retention = "urn:sunat:names:specification:ubl:peru:schema:xsd:Retention-1";
    public static readonly XNamespace Perception = "urn:sunat:names:specification:ubl:peru:schema:xsd:Perception-1";
    private static readonly XNamespace Cac = UblInvoiceBuilder.Cac, Cbc = UblInvoiceBuilder.Cbc, Ext = UblInvoiceBuilder.Ext, Ds = UblInvoiceBuilder.Ds, Sac = SummaryXmlBuilder.Sac;

    private static string N(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);
    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static XElement Amount(XName name, decimal v) => new(name, new XAttribute("currencyID", "PEN"), N(v));

    private static XElement Party(XName wrapper, EInvoiceParty p)
    {
        var party = new XElement(wrapper, new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", p.DocType), p.DocNumber)));
        if (p.TradeName is { Length: > 0 }) party.Add(new XElement(Cac + "PartyName", new XElement(Cbc + "Name", p.TradeName)));
        if (p.Address is { Length: > 0 })
            party.Add(new XElement(Cac + "PostalAddress", new XElement(Cbc + "StreetName", p.Address.Length > 100 ? p.Address[..100] : p.Address)));
        party.Add(new XElement(Cac + "PartyLegalEntity", new XElement(Cbc + "RegistrationName", p.Name)));
        return party;
    }

    public static XDocument Build(WithholdingRequest d, EInvoiceParty agent)
    {
        var retention = d.DocTypeCode == WithholdingDocTypes.Retention;
        if (!retention && d.DocTypeCode != WithholdingDocTypes.Perception) throw new NotSupportedException($"Tipo de comprobante no soportado: {d.DocTypeCode}.");
        var ns = retention ? Retention : Perception;
        var word = retention ? "Retention" : "Perception";
        decimal Net(WithholdingLine l) => retention ? l.Paid - l.Amount : l.Paid + l.Amount;

        var root = new XElement(ns + word,
            new XAttribute(XNamespace.Xmlns + "cac", Cac), new XAttribute(XNamespace.Xmlns + "cbc", Cbc), new XAttribute(XNamespace.Xmlns + "ext", Ext),
            new XAttribute(XNamespace.Xmlns + "ds", Ds), new XAttribute(XNamespace.Xmlns + "sac", Sac),
            new XElement(Ext + "UBLExtensions", new XElement(Ext + "UBLExtension", new XElement(Ext + "ExtensionContent"))),
            new XElement(Cbc + "UBLVersionID", "2.0"),
            new XElement(Cbc + "CustomizationID", "1.0"),
            new XElement(Cac + "Signature",
                new XElement(Cbc + "ID", UblInvoiceBuilder.SignatureId),
                new XElement(Cac + "SignatoryParty",
                    new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", agent.DocNumber)),
                    new XElement(Cac + "PartyName", new XElement(Cbc + "Name", agent.Name))),
                new XElement(Cac + "DigitalSignatureAttachment", new XElement(Cac + "ExternalReference", new XElement(Cbc + "URI", "#" + UblInvoiceBuilder.SignatureId)))),
            new XElement(Cbc + "ID", $"{d.Series}-{d.Number}"),
            new XElement(Cbc + "IssueDate", Day(d.IssueDate)),
            new XElement(Cbc + "IssueTime", d.IssueTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
            Party(Cac + "AgentParty", agent),
            Party(Cac + "ReceiverParty", d.Receiver),
            new XElement(Sac + $"SUNAT{word}SystemCode", d.RegimeCode),
            new XElement(Sac + $"SUNAT{word}Percent", N(d.Rate * 100m)),
            Amount(Cbc + "TotalInvoiceAmount", d.Lines.Sum(l => l.Amount)),
            Amount(Sac + (retention ? "SUNATTotalPaid" : "SUNATTotalCashed"), d.Lines.Sum(Net)));

        foreach (var l in d.Lines)
            root.Add(new XElement(Sac + $"SUNAT{word}DocumentReference",
                new XElement(Cbc + "ID", new XAttribute("schemeID", l.DocTypeCode), l.Number),
                new XElement(Cbc + "IssueDate", Day(l.IssueDate)),
                Amount(Cbc + "TotalInvoiceAmount", l.Total),
                new XElement(Cac + "Payment", new XElement(Cbc + "ID", l.PaymentNumber), Amount(Cbc + "PaidAmount", l.Paid), new XElement(Cbc + "PaidDate", Day(d.IssueDate))),
                new XElement(Sac + $"SUNAT{word}Information",
                    Amount(Sac + $"SUNAT{word}Amount", l.Amount),
                    new XElement(Sac + $"SUNAT{word}Date", Day(d.IssueDate)),
                    Amount(Sac + (retention ? "SUNATNetTotalPaid" : "SUNATNetTotalCashed"), Net(l)))));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }
}
