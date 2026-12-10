using System.Collections.Concurrent;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;

namespace NovaERP.Modules.EInvoicing;

/// <summary>Certificado con el que se firman los comprobantes del emisor.</summary>
public interface ICertificateProvider
{
    /// <summary>Certificado del emisor o null si no hay uno configurado.</summary>
    X509Certificate2? Get(string ruc);
}

/// <summary>
/// Origen del certificado: archivo PFX de configuración (EInvoicing:CertificatePath y :CertificatePassword, mejor por variable de entorno) o,
/// SOLO si Ose:Mode = emulator, uno autofirmado de prueba generado en memoria (jamás válido ante SUNAT).
/// </summary>
internal sealed class ConfigCertificateProvider(IConfiguration cfg) : ICertificateProvider
{
    private readonly ConcurrentDictionary<string, X509Certificate2> _generated = new();
    private X509Certificate2? _file; private bool _fileLoaded; private readonly object _gate = new();

    public X509Certificate2? Get(string ruc)
    {
        var path = cfg["EInvoicing:CertificatePath"];
        if (!string.IsNullOrWhiteSpace(path))
        {
            lock (_gate)
            {
                if (!_fileLoaded) { _file = X509CertificateLoader.LoadPkcs12FromFile(path, cfg["EInvoicing:CertificatePassword"], X509KeyStorageFlags.Exportable); _fileLoaded = true; }
                return _file;
            }
        }
        if (string.Equals(cfg["Ose:Mode"], "emulator", StringComparison.OrdinalIgnoreCase)) return _generated.GetOrAdd(ruc, r => TestCertificates.CreateSelfSigned(r));
        return null;
    }
}
