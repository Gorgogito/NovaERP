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
    /// <summary>La consulta del ticket responde «en proceso» (98).</summary>
    public sealed record InProcess : Fault;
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
    private readonly HashSet<string> _voided = new(StringComparer.Ordinal);
    private readonly Func<DateOnly> _today;
    private readonly int? _maxAgeDays;

    public OseEmulatorGateway(Func<DateOnly>? today = null, int? maxAgeDays = null)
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

    private readonly Dictionary<string, OseStatus> _tickets = new(StringComparer.Ordinal);

    /// <summary>Toma la siguiente falla solo si aplica a la operación (una «en proceso» espera a la consulta del ticket).</summary>
    private Fault? NextFault(bool isQuery) { lock (_gate) return _faults.Count > 0 && (isQuery || _faults.Peek() is not Fault.InProcess) ? _faults.Dequeue() : null; }

    public Task<OseTicket> SendSummaryAsync(string zipFileName, byte[] zip, CancellationToken ct = default)
    {
        var fault = NextFault(isQuery: false);
        if (fault is Fault.Unavailable) return Task.FromResult(new OseTicket(false, null, "SIMULACION: servicio no disponible (falla inyectada)."));
        var baseName = Path.GetFileNameWithoutExtension(zipFileName);
        var (code, description) = fault is Fault.Reject inj ? (inj.Code, inj.Description) : ValidateBatch(zipFileName, zip);
        var reply = Reply(FileNames.ReceiptZip(baseName), baseName, code, description);
        var ticket = "SIM-" + Guid.NewGuid().ToString("N")[..16];
        lock (_gate) _tickets[ticket] = new(true, code == "0" ? "0" : "99", reply.ReceiptZip, null);
        return Task.FromResult(new OseTicket(true, ticket, null));
    }

    public Task<OseStatus> GetStatusAsync(string ticket, CancellationToken ct = default)
    {
        var fault = NextFault(isQuery: true);
        if (fault is Fault.Unavailable) return Task.FromResult(new OseStatus(false, null, null, "SIMULACION: servicio no disponible (falla inyectada)."));
        if (fault is Fault.InProcess) return Task.FromResult(new OseStatus(true, "98", null, null));
        lock (_gate)
            return Task.FromResult(_tickets.TryGetValue(ticket, out var s) ? s : new OseStatus(false, null, null, "SIMULACION: ticket desconocido (el emulador no conserva tickets al reiniciar)."));
    }

    /// <summary>Abre el ZIP y comprueba el nombre interno y que el XML esté bien formado.</summary>
    private static (XDocument? Doc, byte[] Xml, string Code, string Description) Open(string zipFileName, byte[] zip)
    {
        var baseName = Path.GetFileNameWithoutExtension(zipFileName);
        var (entryName, xml, zipError) = Packaging.UnzipSingle(zip);
        if (zipError is not null) return (null, xml, "EMU-001", zipError);
        if (!string.Equals(Path.GetFileNameWithoutExtension(entryName), baseName, StringComparison.Ordinal) || !entryName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            return (null, xml, "EMU-003", "El XML dentro del ZIP debe llamarse igual que el ZIP.");
        try
        {
            using var ms = new MemoryStream(xml);
            using var reader = XmlReader.Create(ms, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return (XDocument.Load(reader), xml, "0", "");
        }
        catch (XmlException e) { return (null, xml, "EMU-010", "XML mal formado: " + e.Message); }
    }

    private (string Code, string Description) ValidateBatch(string zipFileName, byte[] zip)
    {
        var name = FileNames.ParseBatch(Path.GetFileNameWithoutExtension(zipFileName));
        if (name is null || !zipFileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return ("EMU-002", "Nombre de archivo inválido; formato esperado RUC-RC|RA|RR-AAAAMMDD-n.zip.");
        var (doc, xml, code, description) = Open(zipFileName, zip);
        if (doc is null) return (code, description);
        var (_, sigError) = XmlSigner.Verify(xml);
        if (sigError is not null) return ("EMU-012", sigError);

        // No hay XSD de SUNAT disponibles para estos documentos: solo se comprueban reglas propias.
        var root = doc.Root!;
        var expectedRoot = name.Kind == "RC" ? SummaryXmlBuilder.Summary + "SummaryDocuments" : SummaryXmlBuilder.Voided + "VoidedDocuments";
        if (root.Name != expectedRoot) return ("EMU-060", "El tipo de documento del XML no coincide con el nombre del archivo.");
        if (V(root.Element(Cbc + "ID")) != $"{name.Kind}-{name.Date}-{name.Seq}") return ("EMU-061", "El identificador del XML no coincide con el nombre del archivo.");
        if (V(root.Element(Cac + "AccountingSupplierParty")?.Element(Cbc + "CustomerAssignedAccountID")) != name.Ruc) return ("EMU-024", "El RUC del emisor no coincide con el del nombre del archivo.");
        if (!TryDate(root.Element(Cbc + "ReferenceDate"), out var reference) || !TryDate(root.Element(Cbc + "IssueDate"), out var issue)) return ("EMU-028", "Fecha inválida.");
        if (issue.ToString("yyyyMMdd", CultureInfo.InvariantCulture) != name.Date) return ("EMU-062", "La fecha del identificador no es la de generación.");
        if (reference > issue) return ("EMU-063", "La fecha de los comprobantes no puede ser posterior a la del envío.");
        return name.Kind == "RC" ? SummaryRules(root, name.Ruc) : VoidedRules(root, name.Ruc, name.Kind == "RR");
    }

    private static bool TryDate(XElement? e, out DateOnly date) => DateOnly.TryParseExact(V(e), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>Reglas de las hojas de retenciones y percepciones (sumas, tasa del régimen, importes por documento). No hay XSD que aplicar.</summary>
    private (string, string) WithholdingRules(XDocument doc, byte[] xml, FileNames.Parts parts)
    {
        var (_, sigError) = XmlSigner.Verify(xml);
        if (sigError is not null) return ("EMU-012", sigError);
        var retention = parts.TypeCode == "20";
        var word = retention ? "Retention" : "Perception";
        var sac = SummaryXmlBuilder.Sac;
        var root = doc.Root!;
        if (root.Name != (retention ? WithholdingXmlBuilder.Retention : WithholdingXmlBuilder.Perception) + word) return ("EMU-020", "El tipo de documento del XML no coincide con el nombre del archivo.");
        if (parts.Series[0] != (retention ? 'R' : 'P')) return ("EMU-080", "La serie no corresponde al tipo de comprobante.");
        if (V(root.Element(Cbc + "ID")) != $"{parts.Series}-{parts.Number}") return ("EMU-021", "La numeración del XML no coincide con el nombre del archivo.");
        string Id(string party) => V(root.Element(Cac + party)?.Element(Cac + "PartyIdentification")?.Element(Cbc + "ID"));
        if (Id("AgentParty") != parts.Ruc) return ("EMU-024", "El RUC del emisor no coincide con el del nombre del archivo.");
        if (Id("ReceiverParty").Length == 0 || Id("ReceiverParty") == parts.Ruc) return ("EMU-081", "El receptor es obligatorio y no puede ser el emisor.");

        var rate = D(root.Element(sac + $"SUNAT{word}Percent"));
        var expected = (retention, V(root.Element(sac + $"SUNAT{word}SystemCode"))) switch { (true, "01") => 3m, (true, "02") => 6m, (false, "01") => 2m, (false, "02") => 1m, (false, "03") => 0.5m, _ => -1m };
        if (rate != expected) return ("EMU-082", "La tasa no corresponde al régimen.");
        var lines = root.Elements(sac + $"SUNAT{word}DocumentReference").ToList();
        if (lines.Count == 0) return ("EMU-083", "Falta el documento relacionado.");
        decimal total = 0, net = 0;
        foreach (var l in lines)
        {
            var info = l.Element(sac + $"SUNAT{word}Information");
            var paid = D(l.Element(Cac + "Payment")?.Element(Cbc + "PaidAmount"));
            var amount = D(info?.Element(sac + $"SUNAT{word}Amount"));
            var lineNet = D(info?.Element(sac + (retention ? "SUNATNetTotalPaid" : "SUNATNetTotalCashed")));
            if (Math.Abs(amount - paid * rate / 100m) > 1m || Math.Abs(lineNet - (retention ? paid - amount : paid + amount)) > 1m)
                return ("EMU-084", "Los importes del documento relacionado no son correctos.");
            total += amount; net += lineNet;
        }
        if (total != D(root.Element(Cbc + "TotalInvoiceAmount")) || net != D(root.Element(sac + (retention ? "SUNATTotalPaid" : "SUNATTotalCashed"))))
            return ("EMU-085", "Los totales no son la suma de los documentos relacionados.");
        return ("0", $"El comprobante de {(retention ? "retención" : "percepción")} ha sido aceptado");
    }

    /// <summary>Percepción en la venta al contado: reglas 2798, 3093, 3233, 3308, 3309 y 3330 de la hoja de factura.</summary>
    private static (string, string)? PerceptionRules(XElement inv, bool perceived)
    {
        var charge = inv.Elements(Cac + "AllowanceCharge").FirstOrDefault(a => V(a.Element(Cbc + "AllowanceChargeReasonCode")) is "51" or "52" or "53");
        var terms = inv.Elements(Cac + "PaymentTerms").FirstOrDefault(t => V(t.Element(Cbc + "ID")) == "Percepcion");
        if (!perceived) return charge is null && terms is null ? null : ("EMU-090", "La percepción solo se consigna en la operación 2001.");
        if (charge is null || terms is null) return ("EMU-091", "La operación 2001 exige el cargo de percepción y el total con percepción.");
        if (!inv.Elements(Cac + "PaymentTerms").Any(t => V(t.Element(Cbc + "PaymentMeansID")) == "Contado")) return ("EMU-092", "La percepción en el comprobante solo aplica al contado.");
        var amount = D(charge.Element(Cbc + "Amount"));
        var baseAmount = D(charge.Element(Cbc + "BaseAmount"));
        if (V(charge.Element(Cbc + "ChargeIndicator")) != "true" || baseAmount <= 0 || Math.Abs(amount - baseAmount * D(charge.Element(Cbc + "MultiplierFactorNumeric"))) > 1m)
            return ("EMU-093", "El monto de la percepción no corresponde a su base y tasa.");
        var payable = D(inv.Element(Cac + "LegalMonetaryTotal")?.Element(Cbc + "PayableAmount"));
        return Math.Abs(D(terms.Element(Cbc + "Amount")) - payable - amount) > 1m ? ("EMU-094", "El total con percepción no es el importe más la percepción.") : null;
    }

    private (string, string) SummaryRules(XElement root, string ruc)
    {
        var lines = root.Elements(SummaryXmlBuilder.Sac + "SummaryDocumentsLine").ToList();
        if (lines.Count is 0 or > SummaryXmlBuilder.MaxLines) return ("EMU-064", "El resumen debe tener de 1 a 500 líneas.");
        var keys = new List<(string Key, string Condition)>();
        foreach (var l in lines)
        {
            var type = V(l.Element(Cbc + "DocumentTypeCode")); var id = V(l.Element(Cbc + "ID")).Split('-');
            if (type is not ("03" or "07" or "08")) return ("EMU-065", "El resumen solo admite boletas y sus notas.");
            if (id.Length != 2 || id[0].Length != 4 || id[0][0] != 'B' || !long.TryParse(id[1], out var n) || n < 1 || id[1].Length > 8) return ("EMU-066", "Numeración inválida en una línea del resumen.");
            var condition = V(l.Element(Cac + "Status")?.Element(Cbc + "ConditionCode"));
            if (condition is not ("1" or "3")) return ("EMU-067", "Estado de ítem no soportado (1 adicionar, 3 anulado).");
            if (type != "03" && l.Element(Cac + "BillingReference") is null) return ("EMU-068", "Una nota debe indicar la boleta que modifica.");
            var total = D(l.Element(SummaryXmlBuilder.Sac + "TotalAmount"));
            var values = l.Elements(SummaryXmlBuilder.Sac + "BillingPayment").Sum(p => D(p.Element(Cbc + "PaidAmount")));
            var igv = D(l.Element(Cac + "TaxTotal")?.Element(Cbc + "TaxAmount"));
            if (D(l.Element(Cac + "TaxTotal")?.Element(Cac + "TaxSubtotal")?.Element(Cac + "TaxCategory")?.Element(Cbc + "Percent")) <= 0)
                return ("EMU-069", "Falta la tasa del IGV en una línea del resumen.");
            if (Math.Abs(values + igv - total) > 0.01m) return ("EMU-046", "El importe total no es el valor de venta más los tributos.");
            keys.Add(($"{ruc}-{type}-{id[0]}-{n:00000000}", condition));
        }
        if (keys.Select(k => k.Key).Distinct().Count() != keys.Count) return ("EMU-026", "Hay comprobantes repetidos en el resumen.");
        lock (_gate)
        {
            if (keys.Any(k => k.Condition == "1" && _accepted.Contains(k.Key))) return ("EMU-026", "Un comprobante ya fue informado anteriormente.");
            if (keys.Any(k => k.Condition == "3" && _voided.Contains(k.Key))) return ("EMU-070", "El comprobante ya fue dado de baja.");
            foreach (var k in keys) (k.Condition == "1" ? _accepted : _voided).Add(k.Key);
        }
        return ("0", "El resumen diario ha sido aceptado");
    }

    private (string, string) VoidedRules(XElement root, string ruc, bool reversal)
    {
        var sac = SummaryXmlBuilder.Sac;
        var lines = root.Elements(sac + "VoidedDocumentsLine").ToList();
        if (lines.Count is 0 or > SummaryXmlBuilder.MaxLines) return ("EMU-064", "La comunicación de baja debe tener de 1 a 500 líneas.");
        var keys = new List<string>();
        foreach (var l in lines)
        {
            var type = V(l.Element(Cbc + "DocumentTypeCode")); var series = V(l.Element(sac + "DocumentSerialID"));
            // Las boletas y sus notas se anulan solo por el resumen diario (R.S. 000048-2026).
            if (reversal)
            {
                if (!((type == "20" && series.StartsWith('R')) || (type == "40" && series.StartsWith('P'))) || series.Length != 4)
                    return ("EMU-071", "El resumen de reversiones solo admite retenciones (serie R) y percepciones (serie P).");
            }
            else if (type is not ("01" or "07" or "08") || series.Length != 4 || series[0] != 'F') return ("EMU-071", "La comunicación de baja solo admite facturas y sus notas (serie F).");
            if (!long.TryParse(V(l.Element(sac + "DocumentNumberID")), out var n) || n < 1 || n > 99_999_999) return ("EMU-066", "Correlativo inválido en una línea de la baja.");
            if (V(l.Element(sac + "VoidReasonDescription")).Length == 0) return ("EMU-072", "La baja debe indicar el motivo.");
            keys.Add($"{ruc}-{type}-{series}-{n:00000000}");
        }
        if (keys.Distinct().Count() != keys.Count) return ("EMU-026", "Hay comprobantes repetidos en la baja.");
        lock (_gate)
        {
            if (keys.Any(_voided.Contains)) return ("EMU-070", "El comprobante ya fue dado de baja.");
            foreach (var k in keys) _voided.Add(k);
        }
        return ("0", "La comunicación de baja ha sido aceptada");
    }

    private (string Code, string Description) Validate(string zipFileName, byte[] zip)
    {
        if (!zipFileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return ("EMU-001", "El archivo enviado debe ser un ZIP.");
        var baseName = Path.GetFileNameWithoutExtension(zipFileName);
        var parts = FileNames.Parse(baseName);
        if (parts is null) return ("EMU-002", "Nombre de archivo inválido; formato esperado RUC-TT-SSSS-CCCCCCCC.zip.");
        var (doc, xml, openCode, openError) = Open(zipFileName, zip);
        if (doc is null) return (openCode, openError);
        
        if (parts.TypeCode is "20" or "40") return WithholdingRules(doc, xml, parts);

        var expectedRoot = parts.TypeCode switch { "07" => UblInvoiceBuilder.Credit + "CreditNote", "08" => UblInvoiceBuilder.Debit + "DebitNote", _ => UblInvoiceBuilder.Inv + "Invoice" };
        if (doc.Root!.Name != expectedRoot) return ("EMU-020", "El tipo de documento del XML no coincide con el nombre del archivo.");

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
        var isNote = name.TypeCode is "07" or "08";
        var typeCode = isNote ? name.TypeCode : V(inv.Element(Cbc + "InvoiceTypeCode"));
        var lineName = name.TypeCode switch { "07" => "CreditNoteLine", "08" => "DebitNoteLine", _ => "InvoiceLine" };
        var quantityName = name.TypeCode switch { "07" => "CreditedQuantity", "08" => "DebitedQuantity", _ => "InvoicedQuantity" };
        var reference = inv.Element(Cac + "BillingReference")?.Element(Cac + "InvoiceDocumentReference");
        var reasonCode = V(inv.Element(Cac + "DiscrepancyResponse")?.Element(Cbc + "ResponseCode"));
        if (isNote)
        {
            var refType = V(reference?.Element(Cbc + "DocumentTypeCode")); var refId = V(reference?.Element(Cbc + "ID"));
            if (refType is not ("01" or "03") || refId.Length == 0) return ("EMU-050", "La nota debe indicar la factura o boleta que modifica.");
            if (refId[0] != (refType == "03" ? 'B' : 'F') || id.Length == 0 || id[0] != refId[0]) return ("EMU-051", "La serie de la nota debe empezar con la misma letra que el comprobante modificado.");
            var codes = name.TypeCode == "07" ? new[] { "01", "02", "03", "04", "05", "06", "07", "08", "09", "10" } : ["01", "02", "03"];
            if (!codes.Contains(reasonCode)) return ("EMU-052", "Motivo de la nota fuera del catálogo.");
            if (V(inv.Element(Cac + "DiscrepancyResponse")?.Element(Cbc + "Description")).Length == 0) return ("EMU-053", "La nota debe incluir su sustento.");
        }
        if (typeCode != name.TypeCode) return ("EMU-020", "El tipo de documento del XML no coincide con el nombre del archivo.");
        if (id != $"{name.Series}-{name.Number}" && id != $"{name.Series}-{name.Number:00000000}") return ("EMU-021", "La serie y el correlativo del XML no coinciden con el nombre del archivo.");
        var idParts = id.Split('-');
        var isBoleta = typeCode == "03" || (isNote && V(reference?.Element(Cbc + "DocumentTypeCode")) == "03");
        if (idParts.Length != 2 || idParts[0].Length != 4 || idParts[0][0] != (isBoleta ? 'B' : 'F') || !idParts[0].All(char.IsAsciiLetterOrDigit) || idParts[0] != idParts[0].ToUpperInvariant())
            return ("EMU-022", "La serie debe tener 4 caracteres alfanuméricos y empezar con F (factura) o B (boleta).");
        if (!long.TryParse(idParts[1], out var corr) || corr < 1 || idParts[1].Length > 8) return ("EMU-023", "El correlativo debe tener de 1 a 8 dígitos y empezar en 1.");

        var supplierRuc = V(inv.Element(Cac + "AccountingSupplierParty")?.Descendants(Cbc + "ID").FirstOrDefault());
        if (supplierRuc != name.Ruc) return ("EMU-024", "El RUC del emisor no coincide con el del nombre del archivo.");
        if (!PeruDocuments.IsValidRuc(supplierRuc)) return ("EMU-025", "RUC del emisor inválido.");

        var customerId = inv.Element(Cac + "AccountingCustomerParty")?.Descendants(Cbc + "ID").FirstOrDefault();
        var customerType = customerId?.Attribute("schemeID")?.Value;
        if (!isBoleta && (customerType != "6" || !PeruDocuments.IsValidRuc(V(customerId)))) return ("EMU-027", "En una factura el adquirente debe identificarse con un RUC válido (tipo 6).");

        if (!DateOnly.TryParseExact(V(inv.Element(Cbc + "IssueDate")), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var issue)) return ("EMU-028", "Fecha de emisión inválida.");
        if (issue > _today()) return ("EMU-029", "La fecha de emisión no puede ser futura.");
        // Plazo propio del emulador: 7 días, o 3 para lo emitido desde 2027 (RS 000048-2026).
        var maxAge = _maxAgeDays ?? (issue >= new DateOnly(2027, 1, 1) ? 3 : 7);
        if (issue < _today().AddDays(-maxAge)) return ("EMU-030", $"La fecha de emisión excede el plazo de envío ({maxAge} días) del emulador.");
        var currency = V(inv.Element(Cbc + "DocumentCurrencyCode"));
        if (currency is not ("PEN" or "USD" or "EUR")) return ("EMU-031", "Moneda no soportada.");
        if (!isNote)
        {
            var operation = inv.Element(Cbc + "InvoiceTypeCode")?.Attribute("listID")?.Value;
            if (operation is not ("0101" or "1001" or "1002" or "1004" or "2001"))
                return ("EMU-032", "Tipo de operación no soportado por el emulador (0101 venta interna; 1001, 1002 o 1004 con detracción; 2001 con percepción).");
            if (PerceptionRules(inv, operation == "2001") is { } perceptionError) return perceptionError;
            var terms = inv.Elements(Cac + "PaymentTerms").FirstOrDefault(t => V(t.Element(Cbc + "ID")) == "Detraccion");
            if ((operation is "1001" or "1002" or "1004") != (terms is not null)) return ("EMU-033", "La detracción y los tipos de operación 1001, 1002 y 1004 van juntos.");
            if (terms is not null)
            {
                var account = inv.Elements(Cac + "PaymentMeans").FirstOrDefault(m => V(m.Element(Cbc + "ID")) == "Detraccion")?.Element(Cac + "PayeeFinancialAccount");
                if (V(account?.Element(Cbc + "ID")).Length == 0) return ("EMU-034", "Falta la cuenta del Banco de la Nación para la detracción.");
                if (!inv.Elements(Cbc + "Note").Any(n => n.Attribute("languageLocaleID")?.Value == "2006")) return ("EMU-035", "Falta la leyenda de operación sujeta a detracción.");
                var code = V(terms.Element(Cbc + "PaymentMeansID"));
                if ((code == "004") != (operation == "1002") || (code == "027") != (operation == "1004"))
                    return ("EMU-036", "El código de detracción no corresponde al tipo de operación.");
                foreach (var l in inv.Elements(Cac + lineName))
                {
                    if (operation == "1002")
                    {
                        var concepts = l.Elements(Cac + "Item").Elements(Cac + "AdditionalItemProperty").Select(p => V(p.Element(Cbc + "NameCode"))).ToHashSet();
                        if (!new[] { "3001", "3002", "3003", "3004", "3005", "3006" }.All(concepts.Contains))
                            return ("EMU-037", "Faltan datos de los recursos hidrobiológicos (conceptos 3001 a 3006).");
                    }
                    if (operation == "1004")
                    {
                        var delivery = l.Element(Cac + "Delivery");
                        var origin = V(delivery?.Element(Cac + "Despatch")?.Element(Cac + "DespatchAddress")?.Element(Cbc + "ID"));
                        var destination = V(delivery?.Element(Cac + "DeliveryLocation")?.Element(Cac + "Address")?.Element(Cbc + "ID"));
                        var references = delivery?.Elements(Cac + "DeliveryTerms").Select(t => V(t.Element(Cbc + "ID"))).ToHashSet() ?? [];
                        if (origin.Length != 6 || destination.Length != 6 || !new[] { "01", "02", "03" }.All(references.Contains))
                            return ("EMU-038", "Faltan los datos del transporte de carga (ubigeos y valores referenciales 01 a 03).");
                    }
                }
            }
        }

        // importes
        var valid = new HashSet<string> { "10", "20", "30" };
        decimal sumTaxed = 0, sumExempt = 0, sumUnaff = 0, sumLineIgv = 0, sumLines = 0;
        var lines = inv.Elements(Cac + lineName).ToList();
        if (lines.Count == 0) return ("EMU-040", "La factura debe tener al menos una línea.");
        foreach (var line in lines)
        {
            var net = D(line.Element(Cbc + "LineExtensionAmount"));
            var qty = D(line.Element(Cbc + quantityName)); var price = D(line.Element(Cac + "Price")?.Element(Cbc + "PriceAmount"));
            var code = V(line.Descendants(Cbc + "TaxExemptionReasonCode").FirstOrDefault());
            if (!valid.Contains(code)) return ("EMU-041", $"Afectación del IGV no soportada por el emulador: '{code}'.");
            if (qty <= 0 || price < 0 || net < 0) return ("EMU-042", "Cantidad, precio o importe de línea inválidos.");
            var discount = D(line.Element(Cac + "AllowanceCharge")?.Element(Cbc + "Amount")); if (discount == decimal.MinValue) discount = 0;
            if (Math.Abs(decimal.Round(qty * price, 2, MidpointRounding.AwayFromZero) - discount - net) > 0.01m) return ("EMU-043", "El valor de venta del ítem no es cantidad × valor unitario menos descuentos.");
            var unitPrice = D(line.Element(Cac + "PricingReference")?.Element(Cac + "AlternativeConditionPrice")?.Element(Cbc + "PriceAmount"));
            var lineTax = D(line.Element(Cac + "TaxTotal")?.Element(Cbc + "TaxAmount"));
            if (Math.Abs(unitPrice - (net + lineTax) / qty) > 0.01m) return ("EMU-048", "El precio unitario con tributos no es (valor de venta + tributos) / cantidad.");
            sumLines += net;
            switch (code) { case "10": sumTaxed += net; break; case "20": sumExempt += net; break; default: sumUnaff += net; break; }
            sumLineIgv += D(line.Element(Cac + "TaxTotal")?.Element(Cbc + "TaxAmount"));
        }
        var header = inv.Element(Cac + "TaxTotal");
        var igv = D(header?.Element(Cbc + "TaxAmount"));
        var monetary = inv.Element(Cac + (name.TypeCode == "08" ? "RequestedMonetaryTotal" : "LegalMonetaryTotal"));
        var lineExt = D(monetary?.Element(Cbc + "LineExtensionAmount")); var payable = D(monetary?.Element(Cbc + "PayableAmount")); var inclusive = D(monetary?.Element(Cbc + "TaxInclusiveAmount"));
        if (Math.Abs(sumLines - lineExt) > 0.01m) return ("EMU-044", "El total valor de venta no es la suma de los valores de venta por ítem.");

        // anticipos: documentos referenciados, pagos y descuentos globales 04/05/06
        var payments = inv.Elements(Cac + "PrepaidPayment").ToList();
        var advanceDocs = inv.Elements(Cac + "AdditionalDocumentReference").Where(r => r.Element(Cbc + "DocumentStatusCode") is not null).ToList();
        decimal Anticipated(string reason) => inv.Elements(Cac + "AllowanceCharge").Where(a => V(a.Element(Cbc + "AllowanceChargeReasonCode")) == reason).Sum(a => D(a.Element(Cbc + "Amount")));
        decimal advTaxed = Anticipated("04"), advExempt = Anticipated("05"), advUnaff = Anticipated("06");
        var prepaid = monetary?.Element(Cbc + "PrepaidAmount") is { } pa ? D(pa) : 0m;
        if (payments.Count > 0 || prepaid > 0 || advTaxed + advExempt + advUnaff > 0)
        {
            var paid = payments.Sum(p => D(p.Element(Cbc + "PaidAmount")));
            if (payments.Count == 0 || payments.Any(p => D(p.Element(Cbc + "PaidAmount")) <= 0) || Math.Abs(paid - prepaid) > 0.01m) return ("EMU-100", "El total de anticipos no es la suma de los anticipos informados.");
            var ids = payments.Select(p => V(p.Element(Cbc + "ID"))).ToList();
            var linked = advanceDocs.Select(r => V(r.Element(Cbc + "DocumentStatusCode"))).ToList();
            if (ids.Distinct().Count() != ids.Count || !ids.Order().SequenceEqual(linked.Order())) return ("EMU-101", "Cada anticipo debe referenciar su comprobante, con el mismo identificador.");
            if (advanceDocs.Any(r => V(r.Element(Cbc + "DocumentTypeCode")) is not ("02" or "03") || V(r.Element(Cbc + "ID")).Length == 0
                    || V(r.Element(Cac + "IssuerParty")?.Element(Cac + "PartyIdentification")?.Element(Cbc + "ID")).Length != 11))
                return ("EMU-102", "El comprobante de anticipo referenciado está incompleto (serie y número, tipo 02 o 03 y RUC emisor).");
            if (advTaxed + advExempt + advUnaff <= 0) return ("EMU-103", "Falta el descuento global por anticipo (04, 05 o 06).");
        }
        var headerIgv = Math.Round(sumLineIgv - advTaxed * 0.18m, 2, MidpointRounding.AwayFromZero);
        if (advTaxed == 0 ? Math.Abs(sumLineIgv - igv) > 0.01m : Math.Abs(headerIgv - igv) > 1m) return ("EMU-045", "El IGV del comprobante no es la suma del IGV por ítem.");
        var expectedInclusive = prepaid == 0 ? payable : lineExt + sumLineIgv;
        if (Math.Abs(inclusive - expectedInclusive) > 1m || Math.Abs(inclusive - prepaid - payable) > 0.01m) return ("EMU-046", "El importe total no es el total valor de venta más los tributos, menos los anticipos.");
        if (prepaid == 0 && Math.Abs(lineExt + igv - payable) > 0.01m) return ("EMU-046", "El importe total no es el total valor de venta más los tributos.");
        foreach (var sub in header!.Elements(Cac + "TaxSubtotal"))
        {
            var scheme = V(sub.Descendants(Cac + "TaxScheme").First().Element(Cbc + "ID")); var taxable = D(sub.Element(Cbc + "TaxableAmount"));
            var expected = scheme switch { "1000" => sumTaxed - advTaxed, "9997" => sumExempt - advExempt, "9998" => sumUnaff - advUnaff, _ => decimal.MinValue };
            if (Math.Abs(taxable - expected) > 0.01m) return ("EMU-047", $"La base del tributo {scheme} no coincide con las líneas.");
        }
        if (name.TypeCode == "08" && reasonCode == "03" && sumTaxed + sumExempt > 0) return ("EMU-054", "Las notas de débito por penalidades se emiten como operaciones inafectas.");
        var what = name.TypeCode switch { "07" => "Nota de Credito", "08" => "Nota de Debito", "03" => "Boleta", _ => "Factura" };
        return ("0", $"La {what} numero {id}, ha sido aceptada");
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
