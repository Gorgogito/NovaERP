using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Platform.Audit;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Platform.Tenancy;

namespace NovaERP.Modules.Platform.Identity;

internal static class IdentityEndpoints
{
    private const string PgUniqueViolation = "23505";

    public static void Map(IEndpointRouteBuilder app)
    {
        // ---- autenticación (anónima) ----
        app.MapPost("/api/auth/login", async (LoginRequest req, HttpContext ctx, AuthService auth, CancellationToken ct) =>
            ToResult(await auth.LoginAsync(req.Tenant, req.Username, req.Password, ctx.Connection.RemoteIpAddress?.ToString(), ct)));

        app.MapPost("/api/auth/refresh", async (RefreshRequest req, AuthService auth, CancellationToken ct) =>
            ToResult(await auth.RefreshAsync(req.Tenant, req.RefreshToken, ct)));

        app.MapPost("/api/auth/logout", async (HttpContext ctx, AuthService auth, CancellationToken ct) =>
        {
            await auth.LogoutAsync(TenantOf(ctx.User)!, Actor.From(ctx), ct);
            return Results.NoContent();
        }).RequireAuthorization();

        app.MapGet("/api/me", (ClaimsPrincipal u) => Results.Ok(new MeResponse(
            UserIdOf(u), TenantOf(u)!, u.FindFirstValue("preferred_username") ?? "", u.FindFirstValue("name") ?? "",
            u.FindAll(ClaimNames.Permission).Select(c => c.Value).Order().ToList()))).RequireAuthorization();

        // ---- usuarios ----
        var users = app.MapGroup("/api/users");
        users.MapGet("/", (HttpContext ctx, TenantConnections tc, CancellationToken ct) =>
            Db(ctx, tc, async c => Results.Ok(await IdentityStore.ListUsersAsync(c, ct)))).RequireAuthorization(PlatformPermissions.UsersRead);

        users.MapPost("/", (CreateUserRequest req, HttpContext ctx, TenantConnections tc, PasswordService pw, CancellationToken ct) =>
            Db(ctx, tc, async c =>
            {
                var username = req.Username?.Trim() ?? "";
                if (username.Length is < 3 or > 50 || string.IsNullOrWhiteSpace(req.DisplayName) || req.DisplayName.Length > 200)
                    return Problem(400, "Usuario o nombre inválido (usuario: 3 a 50 caracteres).");
                if (PasswordService.Validate(req.Password, username) is { } why) return Problem(400, why);

                await using var tx = await c.BeginTransactionAsync(ct);
                if ((await IdentityStore.MissingRolesAsync(c, tx, req.Roles ?? [], ct)) is { Count: > 0 } missing)
                    return Problem(400, $"Roles inexistentes: {string.Join(", ", missing)}.");
                var id = Guid.NewGuid();
                try { await IdentityStore.InsertUserAsync(c, tx, id, username, req.DisplayName.Trim(), Clean(req.Email), pw.Hash(req.Password), ct); }
                catch (PostgresException e) when (e.SqlState == PgUniqueViolation) { return Problem(409, "Ya existe un usuario con ese nombre."); }
                await IdentityStore.SetUserRolesAsync(c, tx, id, req.Roles ?? [], ct);
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "user.create", "user", id.ToString(), new { username, roles = req.Roles ?? [] }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/users/{id}", await IdentityStore.GetUserAsync(c, id, ct));
            })).RequireAuthorization(PlatformPermissions.UsersManage);

        users.MapPut("/{id:guid}", (Guid id, UpdateUserRequest req, HttpContext ctx, TenantConnections tc, CancellationToken ct) =>
            Db(ctx, tc, async c =>
            {
                if (string.IsNullOrWhiteSpace(req.DisplayName) || req.DisplayName.Length > 200) return Problem(400, "Nombre inválido.");
                await using var tx = await c.BeginTransactionAsync(ct);
                if (req.Roles is not null && (await IdentityStore.MissingRolesAsync(c, tx, req.Roles, ct)) is { Count: > 0 } missing)
                    return Problem(400, $"Roles inexistentes: {string.Join(", ", missing)}.");
                if (!await IdentityStore.UpdateUserAsync(c, tx, id, req.DisplayName.Trim(), Clean(req.Email), req.IsActive, ct))
                    return Results.NotFound();
                if (req.Roles is not null) await IdentityStore.SetUserRolesAsync(c, tx, id, req.Roles, ct);
                if (!req.IsActive) await IdentityStore.RevokeAllRefreshAsync(c, tx, id, ct);
                // Nunca dejar el sistema sin un administrador activo.
                if (await IdentityStore.ActiveAdminCountAsync(c, tx, ct) == 0)
                    return Problem(409, "Debe quedar al menos un administrador activo.");
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "user.update", "user", id.ToString(), new { req.IsActive, roles = req.Roles }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await IdentityStore.GetUserAsync(c, id, ct));
            })).RequireAuthorization(PlatformPermissions.UsersManage);

        users.MapPost("/{id:guid}/password", (Guid id, ResetPasswordRequest req, HttpContext ctx, TenantConnections tc, PasswordService pw, CancellationToken ct) =>
            Db(ctx, tc, async c =>
            {
                var user = await IdentityStore.FindUserByIdAsync(c, id, ct);
                if (user is null) return Results.NotFound();
                if (PasswordService.Validate(req.NewPassword, user.Username) is { } why) return Problem(400, why);
                await using var tx = await c.BeginTransactionAsync(ct);
                await IdentityStore.SetPasswordAsync(c, tx, id, pw.Hash(req.NewPassword), ct);
                await IdentityStore.RevokeAllRefreshAsync(c, tx, id, ct);  // cierra las sesiones abiertas
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "user.password_reset", "user", id.ToString(), null, ct);
                await tx.CommitAsync(ct);
                return Results.NoContent();
            })).RequireAuthorization(PlatformPermissions.UsersManage);

        // ---- auditoría (solo lectura) ----
        app.MapGet("/api/audit", (HttpContext ctx, TenantConnections tc, string? action, string? entity, string? entityId, string? username,
                                   DateTimeOffset? from, DateTimeOffset? to, long? before, int? take) =>
            Db(ctx, tc, async c => Results.Ok(await AuditLog.QueryAsync(c, action, entity, entityId, username, from, to, before, take ?? 50, ctx.RequestAborted))))
            .RequireAuthorization(PlatformPermissions.AuditRead);

        // ---- roles y permisos ----
        var roles = app.MapGroup("/api/roles");
        roles.MapGet("/", (HttpContext ctx, TenantConnections tc, CancellationToken ct) =>
            Db(ctx, tc, async c => Results.Ok(await IdentityStore.ListRolesAsync(c, Cat(ctx), ct)))).RequireAuthorization(PlatformPermissions.RolesRead);

        app.MapGet("/api/permissions", (PermissionCatalog cat) => Results.Ok(cat.All)).RequireAuthorization(PlatformPermissions.RolesRead);

        roles.MapPost("/", (SaveRoleRequest req, HttpContext ctx, TenantConnections tc, CancellationToken ct) =>
            Db(ctx, tc, async c =>
            {
                if (ValidateRole(req, Cat(ctx)) is { } why) return Problem(400, why);
                await using var tx = await c.BeginTransactionAsync(ct);
                var id = Guid.NewGuid();
                try { await IdentityStore.InsertRoleAsync(c, tx, id, req.Code.Trim(), req.Name.Trim(), false, false, req.Permissions, ct); }
                catch (PostgresException e) when (e.SqlState == PgUniqueViolation) { return Problem(409, "Ya existe un rol con ese código."); }
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "role.create", "role", id.ToString(), new { code = req.Code.Trim(), permissions = req.Permissions }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/roles/{id}", (await IdentityStore.ListRolesAsync(c, Cat(ctx), ct)).First(r => r.Id == id));
            })).RequireAuthorization(PlatformPermissions.RolesManage);

        roles.MapPut("/{id:guid}", (Guid id, SaveRoleRequest req, HttpContext ctx, TenantConnections tc, CancellationToken ct) =>
            Db(ctx, tc, async c =>
            {
                if (ValidateRole(req, Cat(ctx)) is { } why) return Problem(400, why);
                await using var tx = await c.BeginTransactionAsync(ct);
                var (found, isSystem) = await IdentityStore.RoleFlagsAsync(c, tx, id, ct);
                if (!found) return Results.NotFound();
                if (isSystem) return Problem(409, "Los roles del sistema no se pueden modificar.");
                try { await IdentityStore.UpdateRoleAsync(c, tx, id, req.Code.Trim(), req.Name.Trim(), ct); }
                catch (PostgresException e) when (e.SqlState == PgUniqueViolation) { return Problem(409, "Ya existe un rol con ese código."); }
                await IdentityStore.ReplacePermissionsAsync(c, tx, id, req.Permissions, ct);
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "role.update", "role", id.ToString(), new { code = req.Code.Trim(), permissions = req.Permissions }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok((await IdentityStore.ListRolesAsync(c, Cat(ctx), ct)).First(r => r.Id == id));
            })).RequireAuthorization(PlatformPermissions.RolesManage);

        roles.MapDelete("/{id:guid}", (Guid id, HttpContext ctx, TenantConnections tc, CancellationToken ct) =>
            Db(ctx, tc, async c =>
            {
                await using var tx = await c.BeginTransactionAsync(ct);
                var (found, isSystem) = await IdentityStore.RoleFlagsAsync(c, tx, id, ct);
                if (!found) return Results.NotFound();
                if (isSystem) return Problem(409, "Los roles del sistema no se pueden eliminar.");
                await IdentityStore.DeleteRoleAsync(c, tx, id, ct);
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "role.delete", "role", id.ToString(), null, ct);
                await tx.CommitAsync(ct);
                return Results.NoContent();
            })).RequireAuthorization(PlatformPermissions.RolesManage);
    }

    private static IReadOnlyList<string> Cat(HttpContext ctx) => ctx.RequestServices.GetRequiredService<PermissionCatalog>().All;

    private static string? ValidateRole(SaveRoleRequest r, IReadOnlyList<string> catalog)
    {
        if (string.IsNullOrWhiteSpace(r.Code) || r.Code.Trim().Length is < 2 or > 50) return "Código de rol inválido (2 a 50 caracteres).";
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 100) return "Nombre de rol inválido.";
        var unknown = (r.Permissions ?? []).Except(catalog).ToList();
        return unknown.Count > 0 ? $"Permisos desconocidos: {string.Join(", ", unknown)}." : null;
    }

    private static IResult ToResult(AuthResult r) => r.Status switch
    {
        AuthStatus.Ok => Results.Ok(r.Tokens),
        AuthStatus.Disabled => Problem(503, "La autenticación no está configurada."),
        _ => Results.Problem("Credenciales inválidas.", statusCode: 401),
    };

    internal static IResult Problem(int status, string detail) => Results.Problem(detail, statusCode: status);
    internal static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    internal static string? TenantOf(ClaimsPrincipal u) => u.FindFirstValue(ClaimNames.Tenant);
    internal static Guid UserIdOf(ClaimsPrincipal u) => Guid.TryParse(u.FindFirstValue("sub") ?? u.FindFirstValue(ClaimTypes.NameIdentifier), out var g) ? g : Guid.Empty;

    /// <summary>Ejecuta la acción sobre la base del tenant que indica el token (revalida que siga activo).</summary>
    internal static async Task<IResult> Db(HttpContext ctx, TenantConnections tc, Func<NpgsqlConnection, Task<IResult>> action)
    {
        var tenant = await tc.ResolveActiveAsync(TenantOf(ctx.User), ctx.RequestAborted);
        if (tenant is null) return Results.Unauthorized();
        await using var conn = await tc.OpenAsync(tenant, ctx.RequestAborted);
        return await action(conn);
    }
}
