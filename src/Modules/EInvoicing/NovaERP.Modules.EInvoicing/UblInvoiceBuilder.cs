using NovaERP.BuildingBlocks;
using System.Globalization;
using System.Xml.Linq;
using NovaERP.Modules.EInvoicing.Contracts;

namespace NovaERP.Modules.EInvoicing;

/// <summary>
/// Genera el XML UBL 2.1 de una factura (01), boleta (03), nota de crédito (07) o de débito (08) a partir de <see cref="EInvoiceData"/>. Estructura según el manual del programador y los anexos de
/// SUNAT leídos (docs/09); los detalles marcados allí como «sin verificar» (CustomizationID, formas de pago a crédito, leyendas) son de la guía XML
/// vigente, que SUNAT no permitió descargar, y deben contrastarse antes de homologar.
/// </summary>
public static class UblInvoiceBuilder
{
    public static readonly XNamespace Inv = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    public static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    public static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    public static readonly XNamespace Ext = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";
    public static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";
    public static readonly XNamespace Credit = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
    public static readonly XNamespace Debit = "urn:oasis:names:specification:ubl:schema:xsd:DebitNote-2";
    public const string SignatureId = "SignSUNAT";

    private static string N(decimal v, int dp = 2) => decimal.Round(v, dp, MidpointRounding.AwayFromZero).ToString("0." + new string('0', dp), CultureInfo.InvariantCulture);

    private static XElement Amount(XName name, decimal v, string cur, int dp = 2) => new(name, new XAttribute("currencyID", cur), N(v, dp));

    /// <summary>Reparte el IGV total entre las líneas gravadas para que la suma de los IGV por ítem sea exactamente el IGV del comprobante.</summary>
    public static IReadOnlyList<decimal> LineIgv(IReadOnlyList<EInvoiceLine> lines, decimal rate, decimal igvTotal)
    {
        var raw = lines.Select(l => l.Affectation == "taxed" ? l.NetAmount * rate : 0m).ToArray();
        var rounded = raw.Select(r => decimal.Round(r, 2, MidpointRounding.ToZero)).ToArray();
        var cents = (int)decimal.Round((igvTotal - rounded.Sum()) * 100m, 0);
        var order = Enumerable.Range(0, lines.Count).Where(i => lines[i].Affectation == "taxed").OrderByDescending(i => raw[i] - rounded[i]).ThenBy(i => i).ToList();
        for (var k = 0; k < Math.Abs(cents) && order.Count > 0; k++) rounded[order[k % order.Count]] += cents > 0 ? 0.01m : -0.01m;
        return rounded;
    }

    private static XElement TaxScheme(string affectation)
    {
        var (code, name, un) = affectation switch { "taxed" => ("1000", "IGV", "VAT"), "exempt" => ("9997", "EXO", "VAT"), "unaffected" => ("9998", "INA", "FRE"), _ => throw new ArgumentOutOfRangeException(nameof(affectation)) };
        return new(Cac + "TaxScheme", new XElement(Cbc + "ID", code), new XElement(Cbc + "Name", name), new XElement(Cbc + "TaxTypeCode", un));
    }

    private static string AffectationCode(string a) => a switch { "taxed" => "10", "exempt" => "20", "unaffected" => "30", _ => throw new ArgumentOutOfRangeException(nameof(a)) };

    private static XElement Party(XName wrapper, EInvoiceParty p, bool issuer)
    {
        var party = new XElement(Cac + "Party",
            new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", p.DocType), p.DocNumber)));
        if (p.TradeName is { Length: > 0 }) party.Add(new XElement(Cac + "PartyName", new XElement(Cbc + "Name", p.TradeName)));
        var legal = new XElement(Cac + "PartyLegalEntity", new XElement(Cbc + "RegistrationName", p.Name));
        if (issuer) legal.Add(new XElement(Cac + "RegistrationAddress", new XElement(Cbc + "AddressTypeCode", "0000")));   // establecimiento anexo: 0000 si no se informa uno registrado
        else if (p.Address is { Length: > 0 }) legal.Add(new XElement(Cac + "RegistrationAddress", new XElement(Cac + "AddressLine", new XElement(Cbc + "Line", p.Address))));
        party.Add(legal);
        return new(wrapper, party);
    }

    /// <summary>XML sin firmar, con el espacio de extensión listo para insertar la firma.</summary>
    public static XDocument Build(EInvoiceData d)
    {
        var isNote = d.DocTypeCode is "07" or "08";
        if (d.DocTypeCode is not ("01" or "03" or "07" or "08")) throw new NotSupportedException($"Tipo de comprobante no soportado: {d.DocTypeCode}.");
        if (isNote != (d.Reference is not null)) throw new ArgumentException("Solo las notas llevan comprobante de referencia, y es obligatorio.");
        var rootNs = d.DocTypeCode switch { "07" => Credit, "08" => Debit, _ => Inv };
        var rootName = d.DocTypeCode switch { "07" => "CreditNote", "08" => "DebitNote", _ => "Invoice" };
        var cur = d.Currency;
        // Con anticipos, las líneas y el total de venta van completos; la base de los tributos y el importe a pagar, netos de lo anticipado.
        var prepaid = d.Prepaid ?? [];
        var prepaidTotal = prepaid.Sum(p => p.Total);
        var prepaidBase = prepaid.Sum(p => p.Base);
        var igvByLine = LineIgv(d.Lines, d.IgvRate, d.Igv + prepaidTotal - prepaidBase);
        var valueTotal = d.Taxable + d.Exempt + d.Unaffected + prepaidBase;

        var root = new XElement(rootNs + rootName,
            new XAttribute(XNamespace.Xmlns + "cac", Cac), new XAttribute(XNamespace.Xmlns + "cbc", Cbc), new XAttribute(XNamespace.Xmlns + "ext", Ext), new XAttribute(XNamespace.Xmlns + "ds", Ds),
            new XElement(Ext + "UBLExtensions", new XElement(Ext + "UBLExtension", new XElement(Ext + "ExtensionContent"))),
            new XElement(Cbc + "UBLVersionID", "2.1"),
            new XElement(Cbc + "CustomizationID", "2.0"),
            new XElement(Cbc + "ID", d.DisplayNumber),
            new XElement(Cbc + "IssueDate", d.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(Cbc + "IssueTime", d.IssueTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)));
        if (!isNote && d.DueDate is { } due) root.Add(new XElement(Cbc + "DueDate", due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        if (!isNote) root.Add(new XElement(Cbc + "InvoiceTypeCode", new XAttribute("listID", d.OperationType), d.DocTypeCode));
        root.Add(
            new XElement(Cbc + "Note", new XAttribute("languageLocaleID", "1000"), AmountInWords.Of(d.Total, cur)),
            d.Perception is null ? null : new XElement(Cbc + "Note", new XAttribute("languageLocaleID", "2000"), "COMPROBANTE DE PERCEPCION"),
            d.Detraction is null ? null : new XElement(Cbc + "Note", new XAttribute("languageLocaleID", "2006"), "Operación sujeta a detracción"),
            new XElement(Cbc + "DocumentCurrencyCode", cur),
            new XElement(Cbc + "LineCountNumeric", d.Lines.Count));
        if (d.Reference is { } note)
            root.Add(
                new XElement(Cac + "DiscrepancyResponse", new XElement(Cbc + "ReferenceID", note.Number), new XElement(Cbc + "ResponseCode", note.ReasonCode), new XElement(Cbc + "Description", note.Reason)),
                new XElement(Cac + "BillingReference", new XElement(Cac + "InvoiceDocumentReference", new XElement(Cbc + "ID", note.Number), new XElement(Cbc + "DocumentTypeCode", note.DocTypeCode))));
        for (var i = 0; i < prepaid.Count; i++)
            root.Add(new XElement(Cac + "AdditionalDocumentReference",
                new XElement(Cbc + "ID", prepaid[i].Number),
                new XElement(Cbc + "DocumentTypeCode", new XAttribute("listAgencyName", "PE:SUNAT"), new XAttribute("listName", "Documento Relacionado"), new XAttribute("listURI", CatalogUri + "12"), prepaid[i].DocTypeCode),
                new XElement(Cbc + "DocumentStatusCode", new XAttribute("listName", "Anticipo"), new XAttribute("listAgencyName", "PE:SUNAT"), i + 1),
                new XElement(Cac + "IssuerParty", new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", "6"), d.Issuer.DocNumber)))));
        root.Add(
            new XElement(Cac + "Signature",
                new XElement(Cbc + "ID", SignatureId),
                new XElement(Cac + "SignatoryParty",
                    new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", d.Issuer.DocNumber)),
                    new XElement(Cac + "PartyName", new XElement(Cbc + "Name", d.Issuer.Name))),
                new XElement(Cac + "DigitalSignatureAttachment", new XElement(Cac + "ExternalReference", new XElement(Cbc + "URI", "#" + SignatureId)))),
            Party(Cac + "AccountingSupplierParty", d.Issuer, true),
            Party(Cac + "AccountingCustomerParty", d.Customer, false));

        // Rutas y atributos según el anexo técnico de la factura electrónica (R.S. 123-2022/SUNAT); catálogo 59: 001 depósito en cuenta.
        if (!isNote && d.Detraction is { } det)
        {
            root.Add(new XElement(Cac + "PaymentMeans", new XElement(Cbc + "ID", "Detraccion"), new XElement(Cbc + "PaymentMeansCode", new XAttribute("listName", "Medio de pago"), new XAttribute("listAgencyName", "PE:SUNAT"),
                    new XAttribute("listURI", CatalogUri + "59"), "001"),
                new XElement(Cac + "PayeeFinancialAccount", new XElement(Cbc + "ID", det.Account))));
            root.Add(new XElement(Cac + "PaymentTerms", new XElement(Cbc + "ID", "Detraccion"), new XElement(Cbc + "PaymentMeansID", new XAttribute("schemeName", "Codigo de detraccion"), new XAttribute("schemeAgencyName", "PE:SUNAT"),
                    new XAttribute("schemeURI", CatalogUri + "54"), det.Code),
                new XElement(Cbc + "PaymentPercent", N(det.Percent)), Amount(Cbc + "Amount", det.Amount, cur)));
        }
        // El monto neto pendiente de pago no incluye la detracción.
        var netDue = d.Total - (d.Detraction?.Amount ?? 0m);

        if (isNote) { }
        else if (d.OnCredit && d.DueDate is { } dd)
        {
            root.Add(new XElement(Cac + "PaymentTerms", new XElement(Cbc + "ID", "FormaPago"), new XElement(Cbc + "PaymentMeansID", "Credito"), Amount(Cbc + "Amount", netDue, cur)));
            root.Add(new XElement(Cac + "PaymentTerms", new XElement(Cbc + "ID", "FormaPago"), new XElement(Cbc + "PaymentMeansID", "Cuota001"), Amount(Cbc + "Amount", netDue, cur),
                new XElement(Cbc + "PaymentDueDate", dd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        }
        else root.Add(new XElement(Cac + "PaymentTerms", new XElement(Cbc + "ID", "FormaPago"), new XElement(Cbc + "PaymentMeansID", "Contado")));

        // Percepción cobrada en la venta al contado (reglas 3093, 3309 y 3330): total con percepción y cargo global del catálogo 53.
        if (!isNote && d.Perception is { } per)
        {
            root.Add(new XElement(Cac + "PaymentTerms", new XElement(Cbc + "ID", "Percepcion"), Amount(Cbc + "Amount", d.Total + per.Amount, cur)));
            root.Add(new XElement(Cac + "AllowanceCharge", new XElement(Cbc + "ChargeIndicator", "true"), new XElement(Cbc + "AllowanceChargeReasonCode", per.ChargeCode),
                new XElement(Cbc + "MultiplierFactorNumeric", N(per.Rate, 5)), Amount(Cbc + "Amount", per.Amount, cur), Amount(Cbc + "BaseAmount", per.Base, cur)));
        }

        for (var i = 0; i < prepaid.Count; i++)
            root.Add(new XElement(Cac + "PrepaidPayment", new XElement(Cbc + "ID", new XAttribute("schemeName", "Anticipo"), new XAttribute("schemeAgencyName", "PE:SUNAT"), i + 1),
                Amount(Cbc + "PaidAmount", prepaid[i].Total, cur), new XElement(Cbc + "PaidDate", prepaid[i].PaidDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        // Descuento global por anticipo (catálogo 53): 04 gravado, 05 exonerado, 06 inafecto.
        foreach (var (affectation, code) in new[] { ("taxed", "04"), ("exempt", "05"), ("unaffected", "06") })
        {
            var anticipated = prepaid.Where(p => p.Affectation == affectation).Sum(p => p.Base);
            if (anticipated > 0)
                root.Add(new XElement(Cac + "AllowanceCharge", new XElement(Cbc + "ChargeIndicator", "false"), new XElement(Cbc + "AllowanceChargeReasonCode", code),
                    Amount(Cbc + "Amount", anticipated, cur), Amount(Cbc + "BaseAmount", anticipated, cur)));
        }

        var taxTotal = new XElement(Cac + "TaxTotal", Amount(Cbc + "TaxAmount", d.Igv, cur));
        void Sub(string aff, decimal taxable, decimal tax)
        {
            if (taxable <= 0 && !(aff == "taxed" && d.Igv > 0)) return;
            taxTotal.Add(new XElement(Cac + "TaxSubtotal", Amount(Cbc + "TaxableAmount", taxable, cur), Amount(Cbc + "TaxAmount", tax, cur),
                new XElement(Cac + "TaxCategory", TaxScheme(aff))));
        }
        Sub("taxed", d.Taxable, d.Igv); Sub("exempt", d.Exempt, 0m); Sub("unaffected", d.Unaffected, 0m);
        root.Add(taxTotal);
        root.Add(new XElement(Cac + (d.DocTypeCode == "08" ? "RequestedMonetaryTotal" : "LegalMonetaryTotal"),
            Amount(Cbc + "LineExtensionAmount", valueTotal, cur), Amount(Cbc + "TaxInclusiveAmount", d.Total + prepaidTotal, cur),
            prepaid.Count == 0 ? null : Amount(Cbc + "PrepaidAmount", prepaidTotal, cur), Amount(Cbc + "PayableAmount", d.Total, cur)));
        var lineName = d.DocTypeCode switch { "07" => "CreditNoteLine", "08" => "DebitNoteLine", _ => "InvoiceLine" };
        var quantityName = d.DocTypeCode switch { "07" => "CreditedQuantity", "08" => "DebitedQuantity", _ => "InvoicedQuantity" };

        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i]; var igv = igvByLine[i];
            var gross = decimal.Round(l.Quantity * l.UnitValue, 2, MidpointRounding.AwayFromZero);
            // Precio unitario con tributos y ya descontado: SUNAT lo recalcula así y rechaza si difiere (regla 3270).
            var unitWithTax = l.Quantity == 0 ? 0 : (l.NetAmount + igv) / l.Quantity;
            var line = new XElement(Cac + lineName,
                new XElement(Cbc + "ID", l.LineNo),
                new XElement(Cbc + quantityName, new XAttribute("unitCode", l.UnitCode), N(l.Quantity, 4)),
                Amount(Cbc + "LineExtensionAmount", l.NetAmount, cur),
                new XElement(Cac + "PricingReference", new XElement(Cac + "AlternativeConditionPrice", Amount(Cbc + "PriceAmount", unitWithTax, cur, 10), new XElement(Cbc + "PriceTypeCode", "01"))));
            if (!isNote && d.Detraction?.Cargo is { } trip) line.Add(CargoDelivery(trip, cur));
            if (l.DiscountPct > 0)
                line.Add(new XElement(Cac + "AllowanceCharge", new XElement(Cbc + "ChargeIndicator", "false"), new XElement(Cbc + "AllowanceChargeReasonCode", "00"),
                    new XElement(Cbc + "MultiplierFactorNumeric", N(l.DiscountPct / 100m, 5)), Amount(Cbc + "Amount", gross - l.NetAmount, cur), Amount(Cbc + "BaseAmount", gross, cur)));
            var category = new XElement(Cac + "TaxCategory");
            if (l.Affectation == "taxed") category.Add(new XElement(Cbc + "Percent", N(d.IgvRate * 100m)));
            category.Add(new XElement(Cbc + "TaxExemptionReasonCode", AffectationCode(l.Affectation)), TaxScheme(l.Affectation));
            line.Add(
                new XElement(Cac + "TaxTotal", Amount(Cbc + "TaxAmount", igv, cur),
                    new XElement(Cac + "TaxSubtotal", Amount(Cbc + "TaxableAmount", l.NetAmount, cur), Amount(Cbc + "TaxAmount", igv, cur), category)),
                new XElement(Cac + "Item", new XElement(Cbc + "Description", l.Description), new XElement(Cac + "SellersItemIdentification", new XElement(Cbc + "ID", l.ItemCode)),
                    !isNote && d.Detraction?.Fishing is { } catch_ ? FishingProperties(catch_) : null),
                new XElement(Cac + "Price", Amount(Cbc + "PriceAmount", l.UnitValue, cur, 6)));
            root.Add(line);
        }
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    private const string CatalogUri = "urn:pe:gob:sunat:cpe:see:gem:catalogos:catalogo";

    /// <summary>Datos del viaje en la línea del transporte de carga (valores referenciales 01 servicio, 02 carga efectiva, 03 carga útil).</summary>
    private static XElement CargoDelivery(CargoTransportData t, string currency)
    {
        static XElement Ubigeo(string code) => new(Cbc + "ID", new XAttribute("schemeAgencyName", "PE:INEI"), new XAttribute("schemeName", "Ubigeos"), code);
        static XElement Street(string line) => new(Cac + "AddressLine", new XElement(Cbc + "Line", line));
        XElement Reference(string id, decimal value) => new(Cac + "DeliveryTerms", new XElement(Cbc + "ID", id), Amount(Cbc + "Amount", value, currency));
        return new XElement(Cac + "Delivery",
            new XElement(Cac + "DeliveryLocation", new XElement(Cac + "Address", Ubigeo(t.DestinationUbigeo), Street(t.DestinationAddress))),
            new XElement(Cac + "Despatch", new XElement(Cbc + "Instructions", t.TripDetail),
                new XElement(Cac + "DespatchAddress", Ubigeo(t.OriginUbigeo), Street(t.OriginAddress))),
            Reference("01", t.ServiceReferenceValue), Reference("02", t.EffectiveLoadReferenceValue), Reference("03", t.NominalLoadReferenceValue));
    }

    /// <summary>Conceptos del catálogo 55 para los recursos hidrobiológicos (3001 a 3006).</summary>
    private static IEnumerable<XElement> FishingProperties(HydrobiologicalData f)
    {
        static XElement Property(string code, string name, params object[] content) => new(Cac + "AdditionalItemProperty",
            new XElement(Cbc + "Name", name),
            new XElement(Cbc + "NameCode", new XAttribute("listName", "Propiedad del item"), new XAttribute("listAgencyName", "PE:SUNAT"), new XAttribute("listURI", CatalogUri + "55"), code),
            content);
        yield return Property("3001", "Matrícula de la embarcación", new XElement(Cbc + "Value", f.VesselPlate));
        yield return Property("3002", "Nombre de la embarcación", new XElement(Cbc + "Value", f.VesselName));
        yield return Property("3003", "Tipo de especie vendida", new XElement(Cbc + "Value", f.Species));
        yield return Property("3004", "Lugar de descarga", new XElement(Cbc + "Value", f.UnloadingPlace));
        yield return Property("3005", "Fecha de descarga",
            new XElement(Cac + "UsabilityPeriod", new XElement(Cbc + "StartDate", f.UnloadingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        yield return Property("3006", "Cantidad de especie vendida", new XElement(Cbc + "ValueQuantity", new XAttribute("unitCode", "TNE"), N(f.Quantity)));
    }
}
