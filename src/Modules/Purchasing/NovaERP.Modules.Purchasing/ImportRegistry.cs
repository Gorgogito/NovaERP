using Npgsql;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Purchasing;

/// <summary>Responde a Tesorería si una DAM ya lleva su percepción dentro de una importación registrada.</summary>
internal sealed class ImportRegistry : IImportRegistry
{
    public async Task<bool> HasPerceptionAsync(NpgsqlConnection c, string damNumber, CancellationToken ct = default)
    {
        // Se compara «aduana-año-número» sin ceros a la izquierda en el número, como se guarda al registrar la importación.
        var parts = damNumber.Trim().Split('-');
        if (parts.Length != 3 || !long.TryParse(parts[2], out var number) || !decimal.TryParse(parts[1], out var year)) return false;
        await using var q = new NpgsqlCommand("select 1 from purchasing.imports where customs_code = @cc and extract(year from date) = @y and dam_number = @dn and perception > 0 and reversed_at is null", c);
        q.Parameters.AddWithValue("cc", parts[0]); q.Parameters.AddWithValue("y", year); q.Parameters.AddWithValue("dn", number);
        return await q.ExecuteScalarAsync(ct) is not null;
    }
}
