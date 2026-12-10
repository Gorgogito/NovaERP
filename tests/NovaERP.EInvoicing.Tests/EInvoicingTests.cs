using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using NovaERP.Modules.EInvoicing;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.OseEmulator;

namespace NovaERP.EInvoicing.Tests;

public class AmountInWordsTests
{
    [Theory]
    [InlineData(0, "CERO")] [InlineData(1, "UNO")] [InlineData(15, "QUINCE")] [InlineData(21, "VEINTIUNO")] [InlineData(31, "TREINTA Y UNO")]
    [InlineData(100, "CIEN")] [InlineData(101, "CIENTO UNO")] [InlineData(118, "CIENTO DIECIOCHO")] [InlineData(999, "NOVECIENTOS NOVENTA Y NUEVE")]
    [InlineData(1000, "MIL")] [InlineData(1001, "MIL UNO")] [InlineData(21000, "VEINTIUN MIL")] [InlineData(31000, "TREINTA Y UN MIL")]
    [InlineData(100000, "CIEN MIL")] [InlineData(1000000, "UN MILLON")] [InlineData(2000000, "DOS MILLONES")] [InlineData(21000000, "VEINTIUN MILLONES")]
    [InlineData(1234567, "UN MILLON DOSCIENTOS TREINTA Y CUATRO MIL QUINIENTOS SESENTA Y SIETE")]
    public void Enteros(long n, string expected) => Assert.Equal(expected, AmountInWords.Integer(n));

    [Fact] public void Importe_con_centimos_y_moneda()
    {
        Assert.Equal("SON: CIENTO DIECIOCHO CON 00/100 SOLES", AmountInWords.Of(118m, "PEN"));
        Assert.Equal("SON: MIL CON 50/100 SOLES", AmountInWords.Of(1000.50m, "PEN"));
        Assert.Equal("SON: DOS CON 05/100 DOLARES AMERICANOS", AmountInWords.Of(2.05m, "USD"));
    }
}

public class FileNamesTests
{
    [Fact] public void Arma_y_lee_nombres()
    {
        var b = FileNames.Base("20100066603", "01", "F001", 1);
        Assert.Equal("20100066603-01-F001-00000001", b);
        Assert.Equal("R-" + b + ".zip", FileNames.ReceiptZip(b));
        Assert.Equal(new FileNames.Parts("20100066603", "01", "F001", 1), FileNames.Parse("20100066603-01-F001-1"));   // sin ceros también es válido (manual de SUNAT)
        foreach (var bad in new[] { "123-01-F001-1", "20100066603-99-F001-1", "20100066603-01-F01-1", "20100066603-01-F001-123456789", "20100066603-01-F001-" }) Assert.Null(FileNames.Parse(bad));
    }
}

public class UblAndEmulatorTests : IDisposable
{
    private readonly string _issuerRuc = Ruc("2012345678");
    private readonly string _customerRuc = Ruc("2098765432");
    private readonly X509Certificate2 _cert;
    private readonly DateOnly _today = new(2026, 12, 9);
    private readonly OseEmulatorGateway _ose;

    public UblAndEmulatorTests() { _cert = TestCertificates.CreateSelfSigned(_issuerRuc); _ose = new OseEmulatorGateway(() => _today); }
    public void Dispose() => _cert.Dispose();

    /// <summary>Completa un prefijo de 10 dígitos con el dígito verificador del RUC.</summary>
    private static string Ruc(string first10)
    {
        int[] w = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];
        var sum = first10.Select((c, i) => (c - '0') * w[i]).Sum();
        return first10 + ((11 - sum % 11) % 10);
    }

    private EInvoiceData Data(Action<List<EInvoiceLine>>? lines = null, string series = "F001", long number = 1, DateOnly? issue = null, EInvoiceParty? customer = null,
        decimal? total = null, bool credit = false)
    {
        var ls = new List<EInvoiceLine>
        {
            new(1, "MERC-1", "Mercadería de prueba", "NIU", 4m, 100m, 10m, "taxed", 360m),
            new(2, "SERV-1", "Servicio", "ZZ", 1m, 200m, 0m, "taxed", 200m),
            new(3, "EXO-1", "Exonerado", "NIU", 2m, 25m, 0m, "exempt", 50m),
            new(4, "INA-1", "Inafecto", "NIU", 1m, 10m, 0m, "unaffected", 10m),
        };
        lines?.Invoke(ls);
        var taxable = ls.Where(l => l.Affectation == "taxed").Sum(l => l.NetAmount);
        var exempt = ls.Where(l => l.Affectation == "exempt").Sum(l => l.NetAmount);
        var unaff = ls.Where(l => l.Affectation == "unaffected").Sum(l => l.NetAmount);
        var igv = decimal.Round(taxable * 0.18m, 2, MidpointRounding.AwayFromZero);
        var date = issue ?? _today;
        return new("01", series, number, date, new TimeOnly(10, 30, 0), credit ? date.AddDays(30) : null, "PEN", "0101",
            new("6", _issuerRuc, "EMPRESA EMISORA SAC", "EMISORA"), customer ?? new("6", _customerRuc, "CLIENTE SAC", null, "Av. Lima 123"),
            0.18m, taxable, exempt, unaff, igv, total ?? taxable + exempt + unaff + igv, credit, ls);
    }

    private (string ZipName, byte[] Zip, byte[] Xml) Package(EInvoiceData d, bool sign = true)
    {
        var unsigned = UblInvoiceBuilder.Build(d);
        var xml = sign ? XmlSigner.Sign(unsigned, _cert) : Encoding.UTF8.GetBytes(unsigned.ToString());
        var b = FileNames.Base(_issuerRuc, "01", d.Series, d.Number);
        return (FileNames.Zip(b), Packaging.Zip(FileNames.Xml(b), xml), xml);
    }

    private async Task<ReceiptInfo> Send(string zipName, byte[] zip)
    {
        var r = await _ose.SendBillAsync(zipName, zip);
        Assert.True(r.Delivered, r.TransportError);
        return CdrReader.Parse(r.ReceiptZip!)!;
    }

    [Fact] public async Task Factura_valida_se_acepta_y_el_CDR_lleva_ambiente_simulacion()
    {
        var (n, z, _) = Package(Data());
        var cdr = await Send(n, z);
        Assert.True(cdr.Accepted, cdr.Description);
        Assert.Equal("0", cdr.ResponseCode); Assert.Equal("SIMULACION", cdr.Environment);
        Assert.Contains("[SIMULACION]", cdr.Description);
    }

    [Fact] public async Task Factura_a_credito_y_sin_descuentos_se_acepta()
    {
        var (n, z, _) = Package(Data(credit: true, lines: ls => ls[0] = ls[0] with { DiscountPct = 0m, NetAmount = 400m }));
        Assert.True((await Send(n, z)).Accepted);
    }

    [Fact] public void El_XML_cumple_el_esquema_UBL_y_tiene_la_estructura_esperada()
    {
        var doc = UblInvoiceBuilder.Build(Data());
        var cac = UblInvoiceBuilder.Cac; var cbc = UblInvoiceBuilder.Cbc;
        Assert.Equal("F001-00000001", doc.Root!.Element(cbc + "ID")!.Value);
        Assert.Equal("SON: SETECIENTOS VEINTE CON 80/100 SOLES", doc.Root.Element(cbc + "Note")!.Value);   // 560 gravado + 50 + 10 + IGV 100.80
        Assert.Equal(4, doc.Root.Elements(cac + "InvoiceLine").Count());
        Assert.Equal("10", doc.Root.Elements(cac + "InvoiceLine").First().Descendants(cbc + "TaxExemptionReasonCode").First().Value);
        Assert.Equal("20", doc.Root.Elements(cac + "InvoiceLine").ElementAt(2).Descendants(cbc + "TaxExemptionReasonCode").First().Value);
        Assert.Equal("0101", doc.Root.Element(cbc + "InvoiceTypeCode")!.Attribute("listID")!.Value);
    }

    /// <summary>Reglas 3270 (precio unitario con tributos, ya descontado) y 2992 (tasa en el resumen) de SUNAT.</summary>
    [Fact] public void Precio_con_descuento_y_tasa_del_resumen_siguen_las_reglas_de_SUNAT()
    {
        var cac = UblInvoiceBuilder.Cac; var cbc = UblInvoiceBuilder.Cbc;
        var prices = UblInvoiceBuilder.Build(Data()).Root!.Elements(cac + "InvoiceLine")
            .Select(l => decimal.Parse(l.Element(cac + "PricingReference")!.Element(cac + "AlternativeConditionPrice")!.Element(cbc + "PriceAmount")!.Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
        Assert.Equal(106.2m, prices[0]);                                   // 4 × 100 menos 10 %, más IGV, entre 4

        var summary = SummaryXmlBuilder.DailySummary("RC-20261209-1", _today, _today, Data().Issuer,
            [new SummaryLine("03", "B001-00000001", 1, new SummaryData("1", "12345678", "PEN", 100m, 0m, 0m, 18m, 118m))]);
        Assert.Equal("18.00", summary.Descendants(cbc + "Percent").Single().Value);
    }

    [Fact] public void Reparto_del_IGV_por_linea_suma_exactamente_el_IGV_del_comprobante()
    {
        var lines = new List<EInvoiceLine> { new(1, "A", "a", "NIU", 1, 33.33m, 0, "taxed", 33.33m), new(2, "B", "b", "NIU", 1, 33.33m, 0, "taxed", 33.33m), new(3, "C", "c", "NIU", 1, 33.34m, 0, "taxed", 33.34m), new(4, "D", "d", "NIU", 1, 5m, 0, "exempt", 5m) };
        var igv = decimal.Round(100m * 0.18m, 2);   // 18.00
        var parts = UblInvoiceBuilder.LineIgv(lines, 0.18m, igv);
        Assert.Equal(igv, parts.Sum()); Assert.Equal(0m, parts[3]);
    }

    [Fact] public async Task Documento_alterado_despues_de_firmar_se_rechaza()
    {
        var (n, _, xml) = Package(Data());
        var tampered = Encoding.UTF8.GetString(xml).Replace("CLIENTE SAC", "OTRO CLIENTE");
        var cdr = await Send(n, Packaging.Zip(FileNames.Xml(Path.GetFileNameWithoutExtension(n)), Encoding.UTF8.GetBytes(tampered)));
        Assert.False(cdr.Accepted); Assert.Equal("EMU-012", cdr.ResponseCode);
    }

    [Fact] public async Task Sin_firma_se_rechaza()
    {
        var (n, z, _) = Package(Data(), sign: false);                      // ExtensionContent vacío incumple el esquema antes de llegar a la firma
        Assert.Equal("EMU-011", (await Send(n, z)).ResponseCode);
        var doc = UblInvoiceBuilder.Build(Data(number: 2));                // con contenido de extensión pero sin ds:Signature
        doc.Descendants(UblInvoiceBuilder.Ext + "ExtensionContent").First().Add(new XElement(XNamespace.Get("urn:novaerp:test") + "Otro"));
        var b = FileNames.Base(_issuerRuc, "01", "F001", 2);
        Assert.Equal("EMU-012", (await Send(FileNames.Zip(b), Packaging.Zip(FileNames.Xml(b), Encoding.UTF8.GetBytes(doc.ToString())))).ResponseCode);
    }

    [Fact] public async Task Serie_de_boleta_en_una_factura_se_rechaza()
    {
        var (n, z, _) = Package(Data(series: "B001"));
        Assert.Equal("EMU-022", (await Send(n, z)).ResponseCode);
    }

    [Fact] public async Task Adquirente_con_RUC_invalido_o_sin_RUC_se_rechaza()
    {
        var (n, z, _) = Package(Data(customer: new("6", "20123456789", "X SAC")));          // dígito verificador incorrecto
        Assert.Equal("EMU-027", (await Send(n, z)).ResponseCode);
        var (n2, z2, _) = Package(Data(number: 2, customer: new("1", "12345678", "Persona")));
        Assert.Equal("EMU-027", (await Send(n2, z2)).ResponseCode);
    }

    [Fact] public async Task Importes_inconsistentes_se_rechazan()
    {
        var (n, z, _) = Package(Data(total: 5m));      // el importe total no es valor de venta + IGV
        var code = (await Send(n, z)).ResponseCode;
        Assert.Contains(code, new[] { "EMU-046" });
    }

    [Fact] public async Task Linea_con_valor_de_venta_que_no_cuadra_se_rechaza()
    {
        var (n, z, _) = Package(Data(lines: ls => ls[1] = ls[1] with { NetAmount = 150m }));
        Assert.Equal("EMU-043", (await Send(n, z)).ResponseCode);
    }

    [Fact] public async Task Fecha_futura_y_fuera_de_plazo_se_rechazan()
    {
        var (n, z, _) = Package(Data(issue: _today.AddDays(1)));
        Assert.Equal("EMU-029", (await Send(n, z)).ResponseCode);
        var (n2, z2, _) = Package(Data(number: 2, issue: _today.AddDays(-8)));
        Assert.Equal("EMU-030", (await Send(n2, z2)).ResponseCode);
    }

    [Fact] public async Task XML_que_no_cumple_el_esquema_se_rechaza_aunque_este_firmado()
    {
        var doc = UblInvoiceBuilder.Build(Data());
        doc.Root!.Element(UblInvoiceBuilder.Cbc + "IssueDate")!.Remove();            // IssueDate es obligatorio en UBL
        var xml = XmlSigner.Sign(doc, _cert);
        var b = FileNames.Base(_issuerRuc, "01", "F001", 1);
        var cdr = await Send(FileNames.Zip(b), Packaging.Zip(FileNames.Xml(b), xml));
        Assert.Equal("EMU-011", cdr.ResponseCode);
    }

    [Fact] public async Task Nombre_del_ZIP_y_contenido_deben_coincidir()
    {
        var (n, _, xml) = Package(Data());
        Assert.Equal("EMU-003", (await Send(n, Packaging.Zip("otro-nombre.xml", xml))).ResponseCode);
        Assert.Equal("EMU-002", (await Send("factura.zip", Packaging.Zip("factura.xml", xml))).ResponseCode);
        Assert.Equal("EMU-001", (await Send(n, [1, 2, 3])).ResponseCode);
        var (n2, _, xml2) = Package(Data(number: 7));
        var wrongRuc = Path.GetFileNameWithoutExtension(n2).Replace(_issuerRuc, Ruc("2011111111"));
        Assert.Equal("EMU-024", (await Send(wrongRuc + ".zip", Packaging.Zip(wrongRuc + ".xml", xml2))).ResponseCode);
    }

    [Fact] public async Task Reenviar_un_comprobante_aceptado_se_rechaza_como_duplicado()
    {
        var (n, z, _) = Package(Data());
        Assert.True((await Send(n, z)).Accepted);
        Assert.Equal("EMU-026", (await Send(n, z)).ResponseCode);
        Assert.Single(_ose.Accepted);
    }

    [Fact] public async Task Falla_inyectada_servicio_no_disponible_no_registra_el_comprobante()
    {
        var (n, z, _) = Package(Data());
        _ose.InjectNext(new Fault.Unavailable());
        var r = await _ose.SendBillAsync(n, z);
        Assert.False(r.Delivered); Assert.NotNull(r.TransportError); Assert.Null(r.ReceiptZip);
        Assert.True((await Send(n, z)).Accepted);       // reintento posterior funciona
    }

    [Fact] public async Task Falla_inyectada_de_rechazo_devuelve_el_codigo_pedido()
    {
        var (n, z, _) = Package(Data());
        _ose.InjectNext(new Fault.Reject("EMU-900", "Rechazo de prueba"));
        var cdr = await Send(n, z);
        Assert.False(cdr.Accepted); Assert.Equal("EMU-900", cdr.ResponseCode);
        Assert.True((await Send(n, z)).Accepted);       // un rechazo inyectado no consume el número
    }

    [Fact] public void CDR_ilegible_devuelve_null() { Assert.Null(CdrReader.Parse([1, 2, 3])); Assert.Null(CdrReader.Parse(Packaging.Zip("x.xml", "<a/>"u8.ToArray()))); }

    [Fact] public void ZIP_con_mas_de_un_archivo_o_demasiado_grande_se_rechaza()
    {
        using var ms = new MemoryStream();
        using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true)) { z.CreateEntry("a.xml"); z.CreateEntry("b.xml"); }
        Assert.NotNull(Packaging.UnzipSingle(ms.ToArray()).Error);
        Assert.NotNull(Packaging.UnzipSingle(Packaging.Zip("big.xml", new byte[2000]), maxBytes: 1000).Error);
    }
}
