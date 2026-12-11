using System.Reflection;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;

namespace NovaERP.Modules.Accounting.Chart;

internal static class ChartStore
{
    public static async Task<IReadOnlyList<AccountDto>> ListAsync(NpgsqlConnection c, string? q, bool onlyActive, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            select code, name, nature, is_posting, is_active from accounting.accounts
            where (not @a or is_active) and (@q::text is null or code like @q::text || '%' or lower(name) like '%' || lower(@q::text) || '%')
            order by code
            """, c);
        cmd.Parameters.AddWithValue("a", onlyActive);
        cmd.Parameters.AddWithValue("q", (object?)Escape(q) ?? DBNull.Value);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AccountDto>();
        while (await r.ReadAsync(ct)) list.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetBoolean(4)));
        return list;
    }

    private static string? Escape(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public static async Task<AccountDto?> GetAsync(NpgsqlConnection c, string code, CancellationToken ct)
        => (await ListAsync(c, code, false, ct)).FirstOrDefault(a => a.Code == code);

    /// <summary>Cuenta existente más larga que es prefijo propio del código (su "padre" lógico).</summary>
    public static async Task<AccountDto?> ParentOfAsync(NpgsqlConnection c, NpgsqlTransaction tx, string code, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("select code, name, nature, is_posting, is_active from accounting.accounts where @c like code || '%' and code <> @c order by length(code) desc limit 1", c, tx);
        cmd.Parameters.AddWithValue("c", code);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetBoolean(4)) : null;
    }

    public static async Task InsertAsync(NpgsqlConnection c, NpgsqlTransaction tx, AccountDto a, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("insert into accounting.accounts(code, name, nature, is_posting, is_active) values (@c, @n, @na, @p, true)", c, tx);
        cmd.Parameters.AddWithValue("c", a.Code); cmd.Parameters.AddWithValue("n", a.Name.Trim());
        cmd.Parameters.AddWithValue("na", a.Nature); cmd.Parameters.AddWithValue("p", a.IsPosting);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task<bool> UpdateAsync(NpgsqlConnection c, NpgsqlTransaction tx, string code, UpdateAccountRequest r, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("update accounting.accounts set name = @n, is_active = @a where code = @c", c, tx);
        cmd.Parameters.AddWithValue("c", code); cmd.Parameters.AddWithValue("n", r.Name.Trim()); cmd.Parameters.AddWithValue("a", r.IsActive);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Plantilla inicial reducida (recurso embebido). Una cuenta es de detalle si ninguna otra la tiene como prefijo.</summary>
    public static IReadOnlyList<AccountDto> Template()
    {
        var asm = typeof(ChartStore).Assembly;
        var res = asm.GetManifestResourceNames().Single(n => n.EndsWith("pcge-inicial.csv", StringComparison.Ordinal));
        using var reader = new StreamReader(asm.GetManifestResourceStream(res)!);
        var raw = reader.ReadToEnd().Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split(';')).Select(p => (Code: p[0].Trim(), Name: p[1].Trim(), Nature: p[2].Trim())).ToList();
        return raw.Select(a => new AccountDto(a.Code, a.Name, a.Nature, !raw.Any(o => o.Code.Length > a.Code.Length && o.Code.StartsWith(a.Code, StringComparison.Ordinal)), true)).ToList();
    }

    public static async Task<LoadTemplateResult> LoadTemplateAsync(NpgsqlConnection c, NpgsqlTransaction tx, CancellationToken ct)
    {
        int added = 0, skipped = 0;
        foreach (var a in Template())
        {
            // No se crean subcuentas bajo una cuenta que ya admite asientos (empresas con el plan anterior, p. ej. la 4011): se quedan como están.
            await using var cmd = new NpgsqlCommand("""
                insert into accounting.accounts(code, name, nature, is_posting)
                select @c, @n, @na, @p where not exists (select 1 from accounting.accounts where is_posting and code <> @c and @c like code || '%')
                on conflict do nothing
                """, c, tx);
            cmd.Parameters.AddWithValue("c", a.Code); cmd.Parameters.AddWithValue("n", a.Name); cmd.Parameters.AddWithValue("na", a.Nature); cmd.Parameters.AddWithValue("p", a.IsPosting);
            if (await cmd.ExecuteNonQueryAsync(ct) == 1) added++; else skipped++;
        }
        return new(added, skipped);
    }
}
