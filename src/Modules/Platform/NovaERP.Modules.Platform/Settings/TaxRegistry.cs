using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Platform.Audit;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Platform.Identity;
using NovaERP.Modules.Platform.Tenancy;

namespace NovaERP.Modules.Platform.Settings;

internal sealed class TaxRegistry : ITaxRegistry
{
    public async Task<IReadOnlySet<string>> KindsAsync(DbConnection connection, string? ruc, DateOnly date, CancellationToken ct = default)
    {
        var set = new HashSet<string>();
        if (string.IsNullOrWhiteSpace(ruc)) return set;
        await using var cmd = new NpgsqlCommand("select kind from platform.tax_registry where ruc = @r and (since is null or since <= @d)", (NpgsqlConnection)connection);
        cmd.Parameters.AddWithValue("r", ruc); cmd.Parameters.AddWithValue("d", date);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) set.Add(r.GetString(0));
        return set;
    }
}

public sealed record ImportTaxRegistryRequest(string Content);
public sealed record TaxRegistryImport(int Imported, int Ignored);
public sealed record TaxRegistryCount(string Kind, int Count);
public sealed record TaxRegistryEntry(string Kind, string Ruc, string? Name, DateOnly? Since);
public sealed record TaxRegistryStatus(IReadOnlyList<TaxRegistryCount> Counts, IReadOnlyList<TaxRegistryEntry> Matches);

public static class TaxRegistryParser
{
    private static readonly char[] Separators = ['|', ';', '\t', ','];
    private static readonly string[] DateFormats = ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd"];

    /// <summary>
    /// Lee una línea por contribuyente: RUC, razón social y, opcionalmente, la fecha desde la que figura, separados por «|», «;», tabulador o coma.
    /// Se ignoran las líneas que no empiezan con un RUC (encabezados). No se asume ningún formato oficial.
    /// </summary>
    public static (IReadOnlyList<(string Ruc, string? Name, DateOnly? Since)> Rows, int Ignored) Parse(string content)
    {
        var rows = new Dictionary<string, (string, string?, DateOnly?)>();
        var ignored = 0;
        foreach (var line in content.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(line.IndexOfAny(Separators) is var i && i >= 0 ? line[i] : '|', StringSplitOptions.TrimEntries);
            var ruc = parts[0].Trim('"');
            if (ruc.Length != 11 || !ruc.All(char.IsAsciiDigit)) { ignored++; continue; }
            DateOnly? since = null;
            string? name = null;
            foreach (var part in parts.Skip(1).Select(p => p.Trim('"')))
            {
                if (DateOnly.TryParseExact(part, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) since ??= d;
                else if (name is null && part.Length > 0) name = part.Length > 200 ? part[..200] : part;
            }
            rows[ruc] = (ruc, name, since);
        }
        return (rows.Values.ToList(), ignored);
    }
}

internal static class TaxRegistryEndpoints
{
    public static void Map(IEndpointRouteBuilder app, string read, string manage)
    {
        app.MapGet("/api/tax-registry", (HttpContext ctx, TenantConnections tc, string? ruc) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                var ct = ctx.RequestAborted;
                var counts = new List<TaxRegistryCount>();
                await using (var q = new NpgsqlCommand("select kind, count(*)::int from platform.tax_registry group by kind order by kind", c))
                await using (var r = await q.ExecuteReaderAsync(ct)) while (await r.ReadAsync(ct)) counts.Add(new(r.GetString(0), r.GetInt32(1)));
                var matches = new List<TaxRegistryEntry>();
                if (!string.IsNullOrWhiteSpace(ruc))
                {
                    await using var q = new NpgsqlCommand("select kind, ruc, name, since from platform.tax_registry where ruc = @r order by kind", c);
                    q.Parameters.AddWithValue("r", ruc.Trim());
                    await using var r = await q.ExecuteReaderAsync(ct);
                    while (await r.ReadAsync(ct)) matches.Add(new(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetFieldValue<DateOnly>(3)));
                }
                return Results.Ok(new TaxRegistryStatus(counts, matches));
            })).RequireAuthorization(read);

        // Reemplaza por completo el padrón indicado; un contenido sin filas se rechaza para no vaciarlo por error.
        app.MapPost("/api/tax-registry/{kind}", (string kind, ImportTaxRegistryRequest r, HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                var ct = ctx.RequestAborted;
                if (!TaxRegistryKinds.All.Contains(kind)) return IdentityEndpoints.Problem(400, "Padrón desconocido.");
                var (rows, ignored) = TaxRegistryParser.Parse(r.Content ?? "");
                if (rows.Count == 0) return IdentityEndpoints.Problem(400, "No se encontró ninguna línea que empiece con un RUC de 11 dígitos.");
                await using var tx = await c.BeginTransactionAsync(ct);
                await using (var del = new NpgsqlCommand("delete from platform.tax_registry where kind = @k", c, tx))
                { del.Parameters.AddWithValue("k", kind); await del.ExecuteNonQueryAsync(ct); }
                await using (var copy = await c.BeginBinaryImportAsync("copy platform.tax_registry(kind, ruc, name, since) from stdin (format binary)", ct))
                {
                    foreach (var (ruc, name, since) in rows)
                    {
                        await copy.StartRowAsync(ct);
                        await copy.WriteAsync(kind, ct); await copy.WriteAsync(ruc, ct);
                        if (name is null) await copy.WriteNullAsync(ct); else await copy.WriteAsync(name, ct);
                        if (since is { } d) await copy.WriteAsync(d, NpgsqlTypes.NpgsqlDbType.Date, ct); else await copy.WriteNullAsync(ct);
                    }
                    await copy.CompleteAsync(ct);
                }
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "tax_registry.import", "tax_registry", kind, new { rows = rows.Count, ignored }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(new TaxRegistryImport(rows.Count, ignored));
            })).RequireAuthorization(manage);
    }
}
