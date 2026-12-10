using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace NovaERP.Modules.EInvoicing;

/// <summary>Firma XMLDSig envuelta (enveloped) dentro de ext:ExtensionContent, con C14N y RSA-SHA256 (SUNAT 2016 usaba SHA-1; ver docs/09).</summary>
public static class XmlSigner
{
    private static readonly string ExtNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";

    public static byte[] Sign(System.Xml.Linq.XDocument unsigned, X509Certificate2 cert, string signatureId = UblInvoiceBuilder.SignatureId)
    {
        using var rsa = cert.GetRSAPrivateKey() ?? throw new InvalidOperationException("El certificado no tiene clave privada RSA.");
        var doc = new XmlDocument { PreserveWhitespace = true };
        using (var r = unsigned.CreateReader()) doc.Load(r);

        var signed = new SignedXml(doc) { SigningKey = rsa };
        signed.Signature.Id = signatureId;
        signed.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigCanonicalizationUrl;
        signed.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        var reference = new Reference("") { DigestMethod = SignedXml.XmlDsigSHA256Url };
        reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        signed.AddReference(reference);
        var ki = new KeyInfo(); ki.AddClause(new KeyInfoX509Data(cert)); signed.KeyInfo = ki;
        signed.ComputeSignature();

        var nsm = new XmlNamespaceManager(doc.NameTable); nsm.AddNamespace("ext", ExtNs);
        var content = doc.SelectSingleNode("//ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent", nsm) ?? throw new InvalidOperationException("Falta ext:ExtensionContent.");
        content.AppendChild(doc.ImportNode(signed.GetXml(), true));
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false), OmitXmlDeclaration = false })) doc.Save(w);
        return ms.ToArray();
    }

    /// <summary>Verifica la firma incluida; devuelve el certificado del firmante o el motivo del fallo.</summary>
    public static (X509Certificate2? Certificate, string? Error) Verify(byte[] xml)
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        try { using var ms = new MemoryStream(xml); doc.Load(XmlReader.Create(ms, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })); }
        catch (XmlException e) { return (null, "XML mal formado: " + e.Message); }
        var nsm = new XmlNamespaceManager(doc.NameTable); nsm.AddNamespace("ext", ExtNs); nsm.AddNamespace("ds", SignedXml.XmlDsigNamespaceUrl);
        var nodes = doc.SelectNodes("//ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent/ds:Signature", nsm);
        if (nodes is null || nodes.Count != 1) return (null, "Debe existir exactamente una firma digital en ext:ExtensionContent.");
        var signed = new SignedXml(doc);
        signed.LoadXml((XmlElement)nodes[0]!);
        // Solo se acepta que la firma cubra el documento completo (Reference URI="") para evitar firmas que no protegen el contenido.
        if (signed.SignedInfo!.References.Count != 1 || ((Reference)signed.SignedInfo.References[0]!).Uri != "") return (null, "La firma debe cubrir todo el documento (Reference URI vacío).");
        var cert = signed.KeyInfo.OfType<KeyInfoX509Data>().SelectMany(k => k.Certificates?.Cast<X509Certificate2>() ?? []).FirstOrDefault();
        if (cert is null) return (null, "La firma no incluye el certificado del firmante.");
        return signed.CheckSignature(cert, true) ? (cert, null) : (null, "La firma digital no es válida (el documento fue alterado o la firma no corresponde).");
    }
}

public static class TestCertificates
{
    /// <summary>Certificado autofirmado SOLO para pruebas y el emulador; jamás válido ante SUNAT.</summary>
    public static X509Certificate2 CreateSelfSigned(string ruc, string name = "NovaERP SIMULACION")
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest($"CN={name}, OU=RUC {ruc}, O=SIMULACION", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
    }
}
