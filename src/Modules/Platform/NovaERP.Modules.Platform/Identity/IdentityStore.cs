using Npgsql;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Platform.Identity;

internal sealed record UserRow(Guid Id, string Username, string DisplayName, string? Email, string PasswordHash,
                               bool IsActive, int FailedAttempts, DateTimeOffset? LockedUntil);

internal sealed record RefreshRow(Guid Id, Guid UserId, DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt);

/// <summary>Acceso a datos de identidad. Todas las consultas son parametrizadas.</summary>
internal static class IdentityStore
{
    private const string UserCols = "id, username, display_name, email, password_hash, is_active, failed_attempts, locked_until";

    private static NpgsqlCommand Cmd(NpgsqlConnection c, string sql, NpgsqlTransaction? tx = null, params (string, object?)[] p)
    {
        var cmd = new NpgsqlCommand(sql, c, tx);
        foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    private static UserRow ReadUser(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2),
        r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetInt32(6),
        r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7));

    public static async Task<UserRow?> FindUserByNameAsync(NpgsqlConnection c, string username, CancellationToken ct)
    {
        await using var cmd = Cmd(c, $"select {UserCols} from platform.users where lower(username) = lower(@u)", null, ("u", username));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadUser(r) : null;
    }

    public static async Task<UserRow?> FindUserByIdAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        await using var cmd = Cmd(c, $"select {UserCols} from platform.users where id = @id", null, ("id", id));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadUser(r) : null;
    }

    public static async Task<IReadOnlyList<string>> PermissionsOfAsync(NpgsqlConnection c, Guid userId, IReadOnlyList<string> catalog, CancellationToken ct)
    {
        await using var admin = Cmd(c, "select exists (select 1 from platform.user_roles ur join platform.roles r on r.id = ur.role_id where ur.user_id = @u and r.is_admin)", null, ("u", userId));
        if ((bool)(await admin.ExecuteScalarAsync(ct))!) return catalog;

        await using var cmd = Cmd(c, """
            select distinct rp.permission from platform.user_roles ur
            join platform.role_permissions rp on rp.role_id = ur.role_id where ur.user_id = @u
            """, null, ("u", userId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(0));
        return list;
    }

    public static async Task RegisterFailureAsync(NpgsqlConnection c, Guid userId, int maxAttempts, TimeSpan lockFor, CancellationToken ct)
    {
        await using var cmd = Cmd(c, """
            update platform.users set
                failed_attempts = case when failed_attempts + 1 >= @max then 0 else failed_attempts + 1 end,
                locked_until    = case when failed_attempts + 1 >= @max then now() + @lock else locked_until end
            where id = @id
            """, null, ("max", maxAttempts), ("lock", lockFor), ("id", userId));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task ResetFailuresAsync(NpgsqlConnection c, Guid userId, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "update platform.users set failed_attempts = 0, locked_until = null where id = @id and (failed_attempts <> 0 or locked_until is not null)", null, ("id", userId));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---- refresh tokens ----
    public static async Task AddRefreshAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid id, Guid userId, string hash, DateTimeOffset expires, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "insert into platform.refresh_tokens(id, user_id, token_hash, expires_at) values (@id, @u, @h, @e)", tx,
            ("id", id), ("u", userId), ("h", hash), ("e", expires));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task<RefreshRow?> FindRefreshAsync(NpgsqlConnection c, NpgsqlTransaction tx, string hash, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "select id, user_id, expires_at, revoked_at from platform.refresh_tokens where token_hash = @h for update", tx, ("h", hash));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new RefreshRow(r.GetGuid(0), r.GetGuid(1), r.GetFieldValue<DateTimeOffset>(2), r.IsDBNull(3) ? null : r.GetFieldValue<DateTimeOffset>(3))
            : null;
    }

    public static async Task RevokeRefreshAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid id, Guid? replacedBy, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "update platform.refresh_tokens set revoked_at = now(), replaced_by = @r where id = @id and revoked_at is null", tx, ("r", replacedBy), ("id", id));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task RevokeAllRefreshAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid userId, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "update platform.refresh_tokens set revoked_at = now() where user_id = @u and revoked_at is null", tx, ("u", userId));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---- usuarios ----
    public static async Task<IReadOnlyList<UserDto>> ListUsersAsync(NpgsqlConnection c, CancellationToken ct)
    {
        await using var cmd = Cmd(c, """
            select u.id, u.username, u.display_name, u.email, u.is_active,
                   coalesce(array_agg(r.code order by r.code) filter (where r.code is not null), '{}')
            from platform.users u
            left join platform.user_roles ur on ur.user_id = u.id
            left join platform.roles r on r.id = ur.role_id
            group by u.id order by lower(u.username)
            """);
        cmd.Connection = c;
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var list = new List<UserDto>();
        while (await rd.ReadAsync(ct))
            list.Add(new UserDto(rd.GetGuid(0), rd.GetString(1), rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetString(3), rd.GetBoolean(4), rd.GetFieldValue<string[]>(5)));
        return list;
    }

    public static async Task<UserDto?> GetUserAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
        => (await ListUsersAsync(c, ct)).FirstOrDefault(u => u.Id == id);

    /// <summary>Devuelve los códigos de rol que NO existen (vacío = todos válidos).</summary>
    public static async Task<IReadOnlyList<string>> MissingRolesAsync(NpgsqlConnection c, NpgsqlTransaction? tx, IEnumerable<string> codes, CancellationToken ct)
    {
        var wanted = codes.Select(x => x.ToLowerInvariant()).Distinct().ToArray();
        if (wanted.Length == 0) return [];
        await using var cmd = Cmd(c, "select lower(code) from platform.roles where lower(code) = any(@c)", tx, ("c", wanted));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var found = new HashSet<string>();
        while (await r.ReadAsync(ct)) found.Add(r.GetString(0));
        return wanted.Where(w => !found.Contains(w)).ToList();
    }

    public static async Task InsertUserAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, string username, string display, string? email, string hash, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "insert into platform.users(id, username, display_name, email, password_hash) values (@id, @u, @d, @e, @h)", tx,
            ("id", id), ("u", username), ("d", display), ("e", email), ("h", hash));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task<bool> UpdateUserAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, string display, string? email, bool active, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "update platform.users set display_name = @d, email = @e, is_active = @a, updated_at = now() where id = @id", tx,
            ("d", display), ("e", email), ("a", active), ("id", id));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public static async Task SetUserRolesAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid userId, IEnumerable<string> codes, CancellationToken ct)
    {
        await using (var del = Cmd(c, "delete from platform.user_roles where user_id = @u", tx, ("u", userId))) await del.ExecuteNonQueryAsync(ct);
        var wanted = codes.Select(x => x.ToLowerInvariant()).Distinct().ToArray();
        if (wanted.Length == 0) return;
        await using var ins = Cmd(c, "insert into platform.user_roles(user_id, role_id) select @u, id from platform.roles where lower(code) = any(@c)", tx, ("u", userId), ("c", wanted));
        await ins.ExecuteNonQueryAsync(ct);
    }

    public static async Task SetPasswordAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid userId, string hash, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "update platform.users set password_hash = @h, failed_attempts = 0, locked_until = null, updated_at = now() where id = @id", tx, ("h", hash), ("id", userId));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task<long> ActiveAdminCountAsync(NpgsqlConnection c, NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var cmd = Cmd(c, """
            select count(distinct u.id) from platform.users u
            join platform.user_roles ur on ur.user_id = u.id
            join platform.roles r on r.id = ur.role_id and r.is_admin
            where u.is_active
            """, tx);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ---- roles ----
    public static async Task<IReadOnlyList<RoleDto>> ListRolesAsync(NpgsqlConnection c, IReadOnlyList<string> catalog, CancellationToken ct)
    {
        await using var cmd = Cmd(c, """
            select r.id, r.code, r.name, r.is_system, r.is_admin,
                   coalesce(array_agg(rp.permission order by rp.permission) filter (where rp.permission is not null), '{}')
            from platform.roles r left join platform.role_permissions rp on rp.role_id = r.id
            group by r.id order by lower(r.code)
            """);
        cmd.Connection = c;
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var list = new List<RoleDto>();
        while (await rd.ReadAsync(ct))
        {
            var perms = rd.GetBoolean(4) ? catalog : rd.GetFieldValue<string[]>(5);
            list.Add(new RoleDto(rd.GetGuid(0), rd.GetString(1), rd.GetString(2), rd.GetBoolean(3), perms));
        }
        return list;
    }

    public static async Task InsertRoleAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, string code, string name, bool system, bool admin, IEnumerable<string> permissions, CancellationToken ct)
    {
        await using (var cmd = Cmd(c, "insert into platform.roles(id, code, name, is_system, is_admin) values (@id, @c, @n, @s, @a)", tx,
            ("id", id), ("c", code), ("n", name), ("s", system), ("a", admin))) await cmd.ExecuteNonQueryAsync(ct);
        await ReplacePermissionsAsync(c, tx, id, permissions, ct);
    }

    public static async Task ReplacePermissionsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid roleId, IEnumerable<string> permissions, CancellationToken ct)
    {
        await using (var del = Cmd(c, "delete from platform.role_permissions where role_id = @r", tx, ("r", roleId))) await del.ExecuteNonQueryAsync(ct);
        var perms = permissions.Distinct().ToArray();
        if (perms.Length == 0) return;
        await using var ins = Cmd(c, "insert into platform.role_permissions(role_id, permission) select @r, unnest(@p)", tx, ("r", roleId), ("p", perms));
        await ins.ExecuteNonQueryAsync(ct);
    }

    public static async Task<(bool Found, bool IsSystem)> RoleFlagsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "select is_system from platform.roles where id = @id for update", tx, ("id", id));
        var v = await cmd.ExecuteScalarAsync(ct);
        return v is bool b ? (true, b) : (false, false);
    }

    public static async Task UpdateRoleAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, string code, string name, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "update platform.roles set code = @c, name = @n where id = @id", tx, ("c", code), ("n", name), ("id", id));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task<bool> DeleteRoleAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "delete from platform.roles where id = @id and not is_system", tx, ("id", id));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }
}
