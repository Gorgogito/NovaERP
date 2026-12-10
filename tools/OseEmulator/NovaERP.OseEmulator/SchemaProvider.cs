using System.Reflection;
using System.Xml;
using System.Xml.Schema;

namespace NovaERP.OseEmulator;

/// <summary>Carga los XSD oficiales de UBL 2.1 (OASIS) incrustados en el ensamblado.</summary>
internal static class SchemaProvider
{
    private static readonly Lazy<XmlSchemaSet> Set = new(Build);
    public static XmlSchemaSet Schemas => Set.Value;

    private sealed class EmbeddedResolver : XmlResolver
    {
        private static readonly Assembly Asm = typeof(EmbeddedResolver).Assembly;
        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            var file = Path.GetFileName(absoluteUri.LocalPath);
            var name = Asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + file, StringComparison.Ordinal))
                ?? throw new FileNotFoundException("Esquema no incluido: " + file);
            return Asm.GetManifestResourceStream(name);
        }
    }

    private static XmlSchemaSet Build()
    {
        var resolver = new EmbeddedResolver();
        var set = new XmlSchemaSet { XmlResolver = resolver };
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = resolver };
        foreach (var doc in new[] { "Invoice", "CreditNote", "DebitNote" })
        {
            using var reader = XmlReader.Create($"embedded:///maindoc/UBL-{doc}-2.1.xsd", settings);
            set.Add(null, reader);
        }
        set.Compile();
        return set;
    }
}
