using System.IO.Compression;

namespace NovaERP.Modules.EInvoicing;

public static class Packaging
{
    public static byte[] Zip(string entryName, byte[] content)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var e = z.CreateEntry(entryName, CompressionLevel.Optimal);
            using var s = e.Open(); s.Write(content);
        }
        return ms.ToArray();
    }

    /// <summary>Lee un ZIP con exactamente un archivo; devuelve su nombre y contenido. Límite de tamaño contra bombas de compresión.</summary>
    public static (string Name, byte[] Content, string? Error) UnzipSingle(byte[] zip, int maxBytes = 5_000_000)
    {
        try
        {
            using var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            if (z.Entries.Count != 1) return ("", [], "El ZIP debe contener un único archivo.");
            var e = z.Entries[0];
            if (e.Length > maxBytes) return ("", [], "El archivo descomprimido excede el tamaño permitido.");
            using var s = e.Open(); using var ms = new MemoryStream();
            var buf = new byte[8192]; int n; long total = 0;
            while ((n = s.Read(buf, 0, buf.Length)) > 0) { total += n; if (total > maxBytes) return ("", [], "El archivo descomprimido excede el tamaño permitido."); ms.Write(buf, 0, n); }
            return (e.Name, ms.ToArray(), null);
        }
        catch (InvalidDataException) { return ("", [], "El ZIP está dañado."); }
    }
}
