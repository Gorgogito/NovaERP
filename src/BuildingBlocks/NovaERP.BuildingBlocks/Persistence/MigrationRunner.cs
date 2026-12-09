using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace NovaERP.BuildingBlocks.Persistence;

/// <summary>
/// Aplica scripts SQL embebidos en un ensamblado, en orden alfabético, cada uno en su transacción,
/// y registra lo aplicado en <c>public.__migrations</c> (módulo, script, checksum).
/// - Un script ya aplicado cuyo contenido cambió provoca error (los scripts aplicados son inmutables).
/// - Usa un bloqueo consultivo para que dos procesos no migren la misma base a la vez.
/// Los recursos deben llamarse <c>{prefijo}.{NNNN_nombre}.sql</c>.
/// </summary>
public sealed class MigrationRunner(string module, Assembly assembly, string resourcePrefix)
{
    private static readonly long LockKey = 0x4E6F7661_45525001; // "NovaERP\x01"

    public async Task<IReadOnlyList<string>> ApplyAsync(string connectionString, CancellationToken ct = default)
    {
        var scripts = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(resourcePrefix + ".", StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await Exec(conn, null, $"select pg_advisory_lock({LockKey})", ct);
        try
        {
            await Exec(conn, null, """
                create table if not exists public.__migrations (
                    module     text        not null,
                    script     text        not null,
                    checksum   text        not null,
                    applied_at timestamptz not null default now(),
                    primary key (module, script))
                """, ct);

            var applied = new Dictionary<string, string>();
            await using (var cmd = new NpgsqlCommand("select script, checksum from public.__migrations where module = @m", conn))
            {
                cmd.Parameters.AddWithValue("m", module);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) applied[r.GetString(0)] = r.GetString(1);
            }

            var done = new List<string>();
            foreach (var resource in scripts)
            {
                var name = resource[(resourcePrefix.Length + 1)..];
                var sql = await ReadAsync(resource, ct);
                var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql)));

                if (applied.TryGetValue(name, out var previous))
                {
                    if (previous != checksum)
                        throw new InvalidOperationException($"El script de migración ya aplicado '{module}/{name}' fue modificado. Cree un script nuevo en lugar de editarlo.");
                    continue;
                }

                await using var tx = await conn.BeginTransactionAsync(ct);
                try
                {
                    await Exec(conn, tx, sql, ct);
                    await using var ins = new NpgsqlCommand("insert into public.__migrations(module, script, checksum) values (@m, @s, @c)", conn, tx);
                    ins.Parameters.AddWithValue("m", module);
                    ins.Parameters.AddWithValue("s", name);
                    ins.Parameters.AddWithValue("c", checksum);
                    await ins.ExecuteNonQueryAsync(ct);
                    await tx.CommitAsync(ct);
                }
                catch (Exception ex)
                {
                    await tx.RollbackAsync(ct);
                    throw new InvalidOperationException($"Falló la migración '{module}/{name}': {ex.Message}", ex);
                }
                done.Add(name);
            }
            return done;
        }
        finally
        {
            await Exec(conn, null, $"select pg_advisory_unlock({LockKey})", ct);
        }
    }

    private async Task<string> ReadAsync(string resource, CancellationToken ct)
    {
        await using var s = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(s, Encoding.UTF8);
        return (await reader.ReadToEndAsync(ct)).Replace("\r\n", "\n"); // checksum estable entre sistemas
    }

    private static async Task Exec(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
