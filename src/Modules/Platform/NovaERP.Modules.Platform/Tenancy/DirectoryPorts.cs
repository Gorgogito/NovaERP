using System.Data.Common;
using Npgsql;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Platform.Settings;

namespace NovaERP.Modules.Platform.Tenancy;

internal sealed class UserDirectory : IUserDirectory
{
    public async Task<IReadOnlyList<string>> RoleCodesOfAsync(DbConnection connection, Guid userId, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("select lower(r.code) from platform.user_roles ur join platform.roles r on r.id = ur.role_id where ur.user_id = @u", (NpgsqlConnection)connection);
        cmd.Parameters.AddWithValue("u", userId);
        var l = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) l.Add(r.GetString(0));
        return l;
    }

    public async Task<IReadOnlySet<Guid>> ActiveUsersAsync(DbConnection connection, IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("select id from platform.users where is_active and id = any(@ids)", (NpgsqlConnection)connection);
        cmd.Parameters.AddWithValue("ids", ids.Distinct().ToArray());
        var s = new HashSet<Guid>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) s.Add(r.GetGuid(0));
        return s;
    }

    public async Task<IReadOnlySet<string>> ExistingRolesAsync(DbConnection connection, IEnumerable<string> codes, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("select lower(code) from platform.roles where lower(code) = any(@c)", (NpgsqlConnection)connection);
        cmd.Parameters.AddWithValue("c", codes.Select(x => x.ToLowerInvariant()).Distinct().ToArray());
        var s = new HashSet<string>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) s.Add(r.GetString(0));
        return s;
    }
}

internal sealed class ParametersReader : IParameters
{
    public async Task<ParameterValue?> GetAsync(DbConnection connection, string key, DateOnly date, CancellationToken ct = default)
    {
        var p = await SettingsStore.ParameterOnAsync((NpgsqlConnection)connection, key, date, ct);
        return p is null ? null : new ParameterValue(p.Key, p.ValidFrom, p.Value, p.Source);
    }

    public Task<bool> AddAsync(DbConnection connection, DbTransaction transaction, string key, DateOnly validFrom, string value, string source, Guid? userId, CancellationToken ct = default)
        => SettingsStore.InsertParameterAsync((NpgsqlConnection)connection, (NpgsqlTransaction)transaction, new SaveParameterRequest(key, validFrom, value, source), userId, ct);
}
