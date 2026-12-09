using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Platform.Udf;

internal static class UdfStore
{
    private const string Cols = "id, entity, key, label, data_type, required, options::text, is_searchable, is_active, sort_order";

    private static UdfDefinitionDto Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
        r.GetBoolean(5), r.IsDBNull(6) ? null : JsonSerializer.Deserialize<string[]>(r.GetString(6)), r.GetBoolean(7), r.GetBoolean(8), r.GetInt32(9));

    public static async Task<IReadOnlyList<UdfDefinitionDto>> ListAsync(NpgsqlConnection c, string? entity, bool onlyActive, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"select {Cols} from platform.udf_definitions where (@e::text is null or entity = @e::text) and (not @a or is_active) order by entity, sort_order, key", c);
        cmd.Parameters.AddWithValue("e", (object?)entity ?? DBNull.Value);
        cmd.Parameters.AddWithValue("a", onlyActive);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<UdfDefinitionDto>();
        while (await r.ReadAsync(ct)) l.Add(Read(r));
        return l;
    }

    public static Task<IReadOnlyList<UdfDefinitionDto>> ActiveAsync(NpgsqlConnection c, string entity, CancellationToken ct) => ListAsync(c, entity, true, ct);

    public static async Task<UdfDefinitionDto?> GetAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"select {Cols} from platform.udf_definitions where id = @id", c);
        cmd.Parameters.AddWithValue("id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    private static NpgsqlParameter Options(IReadOnlyList<string>? o) =>
        new("o", NpgsqlDbType.Jsonb) { Value = o is null ? DBNull.Value : JsonSerializer.Serialize(o) };

    public static async Task InsertAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CreateUdfRequest r, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("insert into platform.udf_definitions(id, entity, key, label, data_type, required, options, is_searchable, sort_order) values (@id, @e, @k, @l, @t, @r, @o, @s, @so)", c, tx);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("e", r.Entity); cmd.Parameters.AddWithValue("k", r.Key);
        cmd.Parameters.AddWithValue("l", r.Label.Trim()); cmd.Parameters.AddWithValue("t", r.DataType); cmd.Parameters.AddWithValue("r", r.Required);
        cmd.Parameters.Add(Options(r.Options)); cmd.Parameters.AddWithValue("s", r.IsSearchable); cmd.Parameters.AddWithValue("so", r.SortOrder);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>La clave y el tipo no cambian jamás: los datos ya guardados dependen de ellos.</summary>
    public static async Task<bool> UpdateAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, UpdateUdfRequest r, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("update platform.udf_definitions set label = @l, required = @r, options = @o, is_searchable = @s, is_active = @a, sort_order = @so where id = @id", c, tx);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("l", r.Label.Trim()); cmd.Parameters.AddWithValue("r", r.Required);
        cmd.Parameters.Add(Options(r.Options)); cmd.Parameters.AddWithValue("s", r.IsSearchable); cmd.Parameters.AddWithValue("a", r.IsActive); cmd.Parameters.AddWithValue("so", r.SortOrder);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }
}
