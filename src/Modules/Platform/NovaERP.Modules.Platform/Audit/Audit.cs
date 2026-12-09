using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Npgsql;
using NpgsqlTypes;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Platform.Audit;

internal sealed record Actor(Guid? UserId, string? Username, string? Ip)
{
    public static Actor From(HttpContext ctx) => new(
        Guid.TryParse(ctx.User.FindFirstValue("sub"), out var g) ? g : null,
        ctx.User.FindFirstValue("preferred_username"),
        ctx.Connection.RemoteIpAddress?.ToString());
}

/// <summary>
/// Escribe el registro de auditoría. Se invoca dentro de la MISMA transacción que el cambio auditado:
/// si el cambio se revierte, el registro también; si se confirma, el registro existe.
/// </summary>
internal static class AuditLog
{
    public static async Task WriteAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Actor actor, string action,
        string? entity = null, string? entityId = null, object? detail = null, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand(
            "insert into platform.audit_log(user_id, username, action, entity, entity_id, detail, ip) values (@u, @n, @a, @e, @i, @d, @ip)", c, tx);
        cmd.Parameters.AddWithValue("u", (object?)actor.UserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("n", (object?)Trunc(actor.Username, 100) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("a", action);
        cmd.Parameters.AddWithValue("e", (object?)entity ?? DBNull.Value);
        cmd.Parameters.AddWithValue("i", (object?)entityId ?? DBNull.Value);
        cmd.Parameters.Add(new NpgsqlParameter("d", NpgsqlDbType.Jsonb) { Value = detail is null ? DBNull.Value : JsonSerializer.Serialize(detail) });
        cmd.Parameters.AddWithValue("ip", (object?)actor.Ip ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static string? EscapeLike(string? s) => s?.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public static string? Trunc(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    /// <summary>Lectura paginada por cursor (id descendente). <paramref name="before"/> = último id ya recibido.</summary>
    public static async Task<IReadOnlyList<AuditEntryDto>> QueryAsync(NpgsqlConnection c, string? action, string? entity, string? entityId,
        string? username, DateTimeOffset? from, DateTimeOffset? to, long? before, int take, CancellationToken ct)
    {
        take = Math.Clamp(take, 1, 200);
        await using var cmd = new NpgsqlCommand("""
            select id, at, user_id, username, action, entity, entity_id, detail::text, ip
            from platform.audit_log
            where (@a::text is null or action like @a::text || '%')
              and (@e::text is null or entity = @e::text)
              and (@ei::text is null or entity_id = @ei::text)
              and (@u::text is null or lower(username) = lower(@u::text))
              and (@f::timestamptz is null or at >= @f::timestamptz)
              and (@t::timestamptz is null or at < @t::timestamptz)
              and (@b::bigint is null or id < @b::bigint)
            order by id desc limit @take
            """, c);
        cmd.Parameters.AddWithValue("a", (object?)EscapeLike(action) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("e", (object?)entity ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ei", (object?)entityId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("u", (object?)username ?? DBNull.Value);
        cmd.Parameters.AddWithValue("f", (object?)from ?? DBNull.Value);
        cmd.Parameters.AddWithValue("t", (object?)to ?? DBNull.Value);
        cmd.Parameters.AddWithValue("b", (object?)before ?? DBNull.Value);
        cmd.Parameters.AddWithValue("take", take);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AuditEntryDto>();
        while (await r.ReadAsync(ct))
            list.Add(new AuditEntryDto(r.GetInt64(0), r.GetFieldValue<DateTimeOffset>(1),
                r.IsDBNull(2) ? null : r.GetGuid(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6),
                r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8)));
        return list;
    }
}
