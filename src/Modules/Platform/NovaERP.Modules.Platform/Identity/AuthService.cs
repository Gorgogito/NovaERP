using NovaERP.Modules.Platform.Audit;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Platform.Tenancy;

namespace NovaERP.Modules.Platform.Identity;

internal enum AuthStatus { Ok, Invalid, Disabled }

internal sealed record AuthResult(AuthStatus Status, TokenResponse? Tokens = null);

internal sealed class AuthService(TenantConnections tenants, PasswordService passwords, TokenService tokens, PermissionCatalog catalog)
{
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockFor = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Inicio de sesión. Toda causa de rechazo (cliente inexistente/inactivo, usuario inexistente,
    /// inactivo, bloqueado o contraseña errónea) produce el mismo resultado, para no revelar qué existe.
    /// </summary>
    public async Task<AuthResult> LoginAsync(string? tenantSlug, string? username, string? password, string? ip, CancellationToken ct)
    {
        if (!tokens.Enabled) return new(AuthStatus.Disabled);
        var tenant = await tenants.ResolveActiveAsync(tenantSlug, ct);
        if (tenant is null || string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password) || password.Length > 200)
        {
            _ = passwords.Verify(passwords.DummyHash, password ?? "");   // igualar tiempos
            return new(AuthStatus.Invalid);
        }

        await using var conn = await tenants.OpenAsync(tenant, ct);
        var user = await IdentityStore.FindUserByNameAsync(conn, username.Trim(), ct);
        var ok = passwords.Verify(user?.PasswordHash ?? passwords.DummyHash, password);

        var attempted = new Actor(user?.Id, AuditLog.Trunc(username.Trim(), 100), ip);
        if (user is null || !user.IsActive)
        {
            await AuditLog.WriteAsync(conn, null, attempted, "auth.login_failed", detail: new { reason = user is null ? "unknown_user" : "inactive" }, ct: ct);
            return new(AuthStatus.Invalid);
        }
        if (user.LockedUntil is { } until && until > DateTimeOffset.UtcNow)
        {
            await AuditLog.WriteAsync(conn, null, attempted, "auth.login_failed", "user", user.Id.ToString(), new { reason = "locked" }, ct);
            return new(AuthStatus.Invalid);
        }
        if (!ok)
        {
            await IdentityStore.RegisterFailureAsync(conn, user.Id, MaxFailedAttempts, LockFor, ct);
            await AuditLog.WriteAsync(conn, null, attempted, "auth.login_failed", "user", user.Id.ToString(), new { reason = "bad_password" }, ct);
            return new(AuthStatus.Invalid);
        }

        await IdentityStore.ResetFailuresAsync(conn, user.Id, ct);
        await AuditLog.WriteAsync(conn, null, new Actor(user.Id, user.Username, ip), "auth.login", "user", user.Id.ToString(), null, ct);
        return new(AuthStatus.Ok, await IssueAsync(conn, null, tenant.Slug, user, ct));
    }

    /// <summary>Rotación de refresh token: cada uno sirve una sola vez. Reusar uno ya usado revoca toda la sesión del usuario.</summary>
    public async Task<AuthResult> RefreshAsync(string? tenantSlug, string? refreshToken, CancellationToken ct)
    {
        if (!tokens.Enabled) return new(AuthStatus.Disabled);
        var tenant = await tenants.ResolveActiveAsync(tenantSlug, ct);
        if (tenant is null || string.IsNullOrEmpty(refreshToken) || refreshToken.Length > 200) return new(AuthStatus.Invalid);

        await using var conn = await tenants.OpenAsync(tenant, ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var row = await IdentityStore.FindRefreshAsync(conn, tx, TokenService.HashRefreshToken(refreshToken), ct);
        if (row is null) return new(AuthStatus.Invalid);

        if (row.RevokedAt is not null)
        {
            await IdentityStore.RevokeAllRefreshAsync(conn, tx, row.UserId, ct); // posible robo de token
            await tx.CommitAsync(ct);
            return new(AuthStatus.Invalid);
        }
        var user = await IdentityStore.FindUserByIdAsync(conn, row.UserId, ct);
        if (row.ExpiresAt <= DateTimeOffset.UtcNow || user is null || !user.IsActive)
        {
            await IdentityStore.RevokeRefreshAsync(conn, tx, row.Id, null, ct);
            await tx.CommitAsync(ct);
            return new(AuthStatus.Invalid);
        }

        var result = await IssueAsync(conn, tx, tenant.Slug, user, ct, replaces: row.Id);
        await tx.CommitAsync(ct);
        return new(AuthStatus.Ok, result);
    }

    public async Task LogoutAsync(string tenantSlug, Actor actor, CancellationToken ct)
    {
        var tenant = await tenants.ResolveActiveAsync(tenantSlug, ct);
        if (tenant is null || actor.UserId is not { } userId) return;
        await using var conn = await tenants.OpenAsync(tenant, ct);
        await IdentityStore.RevokeAllRefreshAsync(conn, null, userId, ct);
        await AuditLog.WriteAsync(conn, null, actor, "auth.logout", "user", userId.ToString(), null, ct);
    }

    private async Task<TokenResponse> IssueAsync(Npgsql.NpgsqlConnection conn, Npgsql.NpgsqlTransaction? tx, string tenant, UserRow user, CancellationToken ct, Guid? replaces = null)
    {
        var perms = await IdentityStore.PermissionsOfAsync(conn, user.Id, catalog.All, ct);
        var (access, expires) = tokens.IssueAccessToken(user.Id, tenant, user.Username, user.DisplayName, perms);
        var refresh = TokenService.NewRefreshToken();
        var newId = Guid.NewGuid();
        await IdentityStore.AddRefreshAsync(conn, tx, newId, user.Id, TokenService.HashRefreshToken(refresh), DateTimeOffset.UtcNow + tokens.RefreshLifetime, ct);
        if (replaces is { } old) await IdentityStore.RevokeRefreshAsync(conn, tx, old, newId, ct);
        return new TokenResponse(access, expires, refresh);
    }
}
