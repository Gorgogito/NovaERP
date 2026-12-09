using System.Collections.Concurrent;
using Npgsql;

namespace NovaERP.Modules.Platform.Tenancy;

/// <summary>Resuelve un tenant activo por su identificador (con caché corta) y abre conexiones a su base.</summary>
internal sealed class TenantConnections(TenantDirectory directory)
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<string, (TenantInfo? Info, DateTimeOffset At)> _cache = new();

    /// <summary>Devuelve el tenant solo si existe y está activo; en otro caso null (sin distinguir el motivo).</summary>
    public async Task<TenantInfo?> ResolveActiveAsync(string? slug, CancellationToken ct = default)
    {
        if (!TenantSlug.TryCreate(slug, out var s)) return null;
        if (_cache.TryGetValue(s.Value, out var hit) && DateTimeOffset.UtcNow - hit.At < Ttl)
            return hit.Info?.Status == TenantStatus.Active ? hit.Info : null;

        var info = await directory.FindAsync(s.Value, ct);
        _cache[s.Value] = (info, DateTimeOffset.UtcNow);
        return info?.Status == TenantStatus.Active ? info : null;
    }

    public void Invalidate(string slug) => _cache.TryRemove(slug, out _);

    public async Task<NpgsqlConnection> OpenAsync(TenantInfo tenant, CancellationToken ct = default)
    {
        var conn = new NpgsqlConnection(directory.TenantConnectionString(tenant));
        await conn.OpenAsync(ct);
        return conn;
    }
}
