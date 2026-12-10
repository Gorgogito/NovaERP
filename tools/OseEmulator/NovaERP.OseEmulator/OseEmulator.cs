using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using NovaERP.Modules.EInvoicing;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.MasterData.Contracts;

namespace NovaERP.OseEmulator;

/// <summary>Falla a inyectar en la siguiente recepción (para probar reintentos y rechazos).</summary>
public abstract record Fault
{
    /// <summary>El servicio no responde: el cliente no sabe si el comprobante llegó.</summary>
    public sealed record Unavailable : Fault;
    /// <summary>El servicio rechaza con el código y mensaje dados.</summary>
    public sealed record Reject(string Code, string Description) : Fault;
}

/// <summary>
/// Emulador de un OSE: valida el ZIP, el nombre, el XML contra el esquema UBL 2.1 de OASIS, la firma digital y reglas de negocio tomadas de los anexos
/// de SUNAT (docs/09), y devuelve un CDR. Los códigos de rechazo «EMU-…» son propios: NO son los códigos reales de SUNAT/OSE.
/// Todo resultado lleva el ambiente SIMULACION. Un emulador no demuestra conformidad: la homologación con el OSE real sigue siendo obligatoria.
/// </summary>
public sealed class OseEmulatorGateway : IOseGateway
{
    public const string EnvironmentName = "SIMULACION";
    public string Environment => EnvironmentName;

    private readonly object _gate = new();
    private readonly Queue<Fault> _faults = new();
    private readonly HashSet<string> _accepted = new(StringComparer.Ordinal);
    private readonly Func<DateOnly> _today;
    private readonly int _maxAgeDays;

    public OseEmulatorGateway(Func<DateOnly>? today = null, int maxAgeDays = 7)
    {
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.UtcNow));
        _maxAgeDays = maxAgeDays;
    }

    public void InjectNext(Fault fault) { lock (_gate) _faults.Enqueue(fault); }
    public IReadOnlyCollection<string> Accepted { get { lock (_gate) return _accepted.ToArray(); } }

    public Task<OseResponse> SendBillAsync(string zipFileName, byte[] zip, CancellationToken ct = default)
    {
        Fault? fault; lock (_gate) fault = _faults.Count > 0 ? _faults.Dequeue() : null;
        if (fault is Fault.Unavailable) return Task.FromResult(new OseResponse(false, null, null, "SIMULACION: servicio no disponible (falla inyectada)."));

        var baseName = Path.GetFileNameWithoutExtension(zipFileName);
        var receiptName = FileNames.ReceiptZip(baseName);
        if (fault is Fault.Reject inj) return Task.FromResult(Reply(receiptName, baseName, inj.Code, inj.Description));

        var (code, description) = Validate(zipFileName, zip);
        if (code == "0")
            lock (_gate)
            {
                if (!_accepted.Add(baseName)) (code, description) = ("EMU-026", "El comprobante ya fue recibido anteriormente.");
            }
        return Task.FromResult(Reply(receiptName, baseName, code, description));
    }

    private (string Code, string Description) Validate(string zipFileName, byte[] zip)
    {
        if (!zipFileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return ("EMU-001", "El archivo enviado debe ser un ZIP.");
        var baseName = Path.GetFileNameWithoutExtension(zipFileName);
        var parts = FileNames.Parse(baseName);
        if (parts is null) return ("EMU-002", "Nombre de archivo inválido; formato esperado RUC-TT-SSSS-CCCCCCCC.zip.");
        var (entryName, xml, zipError) = Packaging.UnzipSingle(zip);
        if (zipError is not null) return ("EMU-001", zipError);
        if (!string.Equals(Path.GetFileNameWithoutExtension(entryName), baseName, StringComparison.Ordinal) || !entryName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            return ("EMU-003", "El XML dentro del ZIP debe llamarse igual que el ZIP.");
        if (parts.TypeCode != "01") return ("EMU-004", "El emulador solo procesa facturas (01) por ahora.");

        XDocument doc;
        try
        {
            using var ms = new MemoryStream(xml);
            using var reader = XmlReader.Create(ms, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            doc = XDocument.Load(reader);
        }
        catch (XmlException e) { return ("EMU-010", "XML mal formado: " + e.Message); }

        var errors = new List<string>();
        doc.Validate(SchemaProvider.Schemas, (_, e) => { if (e.Severity == XmlSeverityType.Error) errors.Add(e.Message); });
        if (errors.Count > 0) return ("EMU-011", "El XML no cumple el esquema UBL 2.1: " + errors[0]);

        var (_, sigError) = XmlSigner.Verify(xml);
        if (sigError is not null) return ("EMU-012", sigError);

        return BusinessRules(doc, parts);
    }

    private static readonly XNamespace Cac = UblInvoiceBuilder.Cac, Cbc = UblInvoiceBuilder.Cbc;
    private static string V(XElement? e) => e?.Value.Trim() ?? "";
    private static decimal D(XElement? e) => decimal.TryParse(V(e), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : decimal.MinValue;

    private (string, string) BusinessRules(XDocument doc, FileNames.Parts name)
    {
        var inv = doc.Root!;
        var id = V(inv.Element(Cbc + "ID"));
        var typeCode = V(inv.Element(Cbc + "InvoiceTypeCode"));
        if (typeCode != name.TypeCode) return ("EMU-020", "El tipo de documento del XML no coincide con el nombre del archivo.");
        if (id != $"{name.Series}-{name.Number}" && id != $"{name.Series}-{name.Number:00000000}") return ("EMU-021", "La serie y el correlativo del XML no coinciden con el nombre del archivo.");
        var idParts = id.Split('-');
        if (idParts.Length != 2 || idParts[0].Length != 4 || idParts[0][0] != 'F' || !idParts[0].All(char.IsAsciiLetterOrDigit) || idParts[0] != idParts[0].ToUpperInvariant())
            return ("EMU-022", "La serie de la factura debe tener 4 caracteres alfanuméricos y empezar con F.");
        if (!long.TryParse(idParts[1], out var corr) || corr < 1 || idParts[1].Length > 8) return ("EMU-023", "El correlativo debe tener de 1 a 8 dígitos y empezar en 1.");

        var supplierRuc = V(inv.Element(Cac + "AccountingSupplierParty")?.Descendants(Cbc + "ID").FirstOrDefault());
        if (supplierRuc != name.Ruc) return ("EMU-024", "El RUC del emisor no coincide con el del nombre del archivo.");
        if (!PeruDocuments.IsValidRuc(supplierRuc)) return ("EMU-025", "RUC del emisor inválido.");

        var customerId = inv.Element(Cac + "AccountingCustomerParty")?.Descendants(Cbc + "ID").FirstOrDefault();
        var customerType = customerId?.Attribute("schemeID")?.Value;
        if (customerType != "6" || !PeruDocuments.IsValidRuc(V(customerId))) return ("EMU-027", "En una factura el adquirente debe identificarse con un RUC válido (tipo 6).");

        if (!DateOnly.TryParseExact(V(inv.Element(Cbc + "IssueDate")), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var issue)) return ("EMU-028", "Fecha de emisión inválida.");
        if (issue > _today()) return ("EMU-029", "La fecha de emisión no puede ser futura.");
        if (issue < _today().AddDays(-_maxAgeDays)) return ("EMU-030", $"La fecha de emisión excede el plazo de envío ({_maxAgeDays} días) del emulador.");   // regla de plazo propia del emulador, sin verificar
        var currency = V(inv.Element(Cbc + "DocumentCurrencyCode"));
        if (currency is not ("PEN" or "USD" or "EUR")) return ("EMU-031", "Moneda no soportada.");
        if (inv.Element(Cbc + "InvoiceTypeCode")?.Attribute("listID")?.Value != "0101")
            return ("EMU-032", "Tipo de operación no soportado por el emulador (solo 0101 venta interna).");

        // importes
        var valid = new HashSet<string> { "10", "20", "30" };
        decimal sumTaxed = 0, sumExempt = 0, sumUnaff = 0, sumLineIgv = 0, sumLines = 0;
        var lines = inv.Elements(Cac + "InvoiceLine").ToList();
        if (lines.Count == 0) return ("EMU-040", "La factura debe tener al menos una línea.");
        foreach (var line in lines)
        {
            var net = D(line.Element(Cbc + "LineExtensionAmount"));
            var qty = D(line.Element(Cbc + "InvoicedQuantity")); var price = D(line.Element(Cac + "Price")?.Element(Cbc + "PriceAmount"));
            var code = V(line.Descendants(Cbc + "TaxExemptionReasonCode").FirstOrDefault());
            if (!valid.Contains(code)) return ("EMU-041", $"Afectación del IGV no soportada por el emulador: '{code}'.");
            if (qty <= 0 || price < 0 || net < 0) return ("EMU-042", "Cantidad, precio o importe de línea inválidos.");
            var discount = D(line.Element(Cac + "AllowanceCharge")?.Element(Cbc + "Amount")); if (discount == decimal.MinValue) discount = 0;
            if (Math.Abs(decimal.Round(qty * price, 2, MidpointRounding.AwayFromZero) - discount - net) > 0.01m) return ("EMU-043", "El valor de venta del ítem no es cantidad × valor unitario menos descuentos.");
            sumLines += net;
            switch (code) { case "10": sumTaxed += net; break; case "20": sumExempt += net; break; default: sumUnaff += net; break; }
            sumLineIgv += D(line.Element(Cac + "TaxTotal")?.Element(Cbc + "TaxAmount"));
        }
        var header = inv.Element(Cac + "TaxTotal");
        var igv = D(header?.Element(Cbc + "TaxAmount"));
        var monetary = inv.Element(Cac + "LegalMonetaryTotal");
        var lineExt = D(monetary?.Element(Cbc + "LineExtensionAmount")); var payable = D(monetary?.Element(Cbc + "PayableAmount")); var inclusive = D(monetary?.Element(Cbc + "TaxInclusiveAmount"));
        if (Math.Abs(sumLines - lineExt) > 0.01m) return ("EMU-044", "El total valor de venta no es la suma de los valores de venta por ítem.");
        if (Math.Abs(sumLineIgv - igv) > 0.01m) return ("EMU-045", "El IGV del comprobante no es la suma del IGV por ítem.");
        if (Math.Abs(lineExt + igv - payable) > 0.01m || Math.Abs(inclusive - payable) > 0.01m) return ("EMU-046", "El importe total no es el total valor de venta más los tributos.");
        foreach (var sub in header!.Elements(Cac + "TaxSubtotal"))
        {
            var scheme = V(sub.Descendants(Cac + "TaxScheme").First().Element(Cbc + "ID")); var taxable = D(sub.Element(Cbc + "TaxableAmount"));
            var expected = scheme switch { "1000" => sumTaxed, "9997" => sumExempt, "9998" => sumUnaff, _ => decimal.MinValue };
            if (Math.Abs(taxable - expected) > 0.01m) return ("EMU-047", $"La base del tributo {scheme} no coincide con las líneas.");
        }
        return ("0", $"La Factura numero {id}, ha sido aceptada");
    }

    private OseResponse Reply(string receiptName, string baseName, string code, string description)
    {
        var now = DateTime.UtcNow;
        XNamespace ar = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";
        var doc = new XDocument(new XDeclaration("1.0", "UTF-8", null), new XElement(ar + "ApplicationResponse",
            new XAttribute(XNamespace.Xmlns + "cac", Cac), new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            new XElement(Cbc + "UBLVersionID", "2.0"), new XElement(Cbc + "CustomizationID", "1.0"),
            new XElement(Cbc + "ID", "SIMULACION-" + now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture)),
            new XElement(Cbc + "IssueDate", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), new XElement(Cbc + "IssueTime", now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
            new XElement(Cbc + "ResponseDate", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), new XElement(Cbc + "ResponseTime", now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
            new XElement(Cbc + "Note", new XAttribute("languageLocaleID", "AMBIENTE"), EnvironmentName),
            new XElement(Cac + "DocumentResponse",
                new XElement(Cac + "Response", new XElement(Cbc + "ReferenceID", baseName.Split('-', 2)[^1]), new XElement(Cbc + "ResponseCode", code), new XElement(Cbc + "Description", $"[{EnvironmentName}] {description}")),
                new XElement(Cac + "DocumentReference", new XElement(Cbc + "ID", baseName)))));
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false) })) doc.Save(w);
        return new(true, receiptName, Packaging.Zip("R-" + baseName + ".xml", ms.ToArray()), null);
    }
}
