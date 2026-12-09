namespace NovaERP.Modules.Platform.Contracts;

/// <summary>Contrato público del módulo Platform: lo único que otros módulos pueden conocer.</summary>
public sealed record PlatformInfo(string Module, string Version);

public sealed record CreateTenantRequest(string Slug, string Name, string AdminUsername, string AdminPassword);

public sealed record TenantSummary(string Slug, string Name, string Status, DateTimeOffset CreatedAt);

public sealed record LoginRequest(string Tenant, string Username, string Password);
public sealed record RefreshRequest(string Tenant, string RefreshToken);
public sealed record TokenResponse(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken);
public sealed record MeResponse(Guid UserId, string Tenant, string Username, string DisplayName, IReadOnlyList<string> Permissions);

public sealed record UserDto(Guid Id, string Username, string DisplayName, string? Email, bool IsActive, IReadOnlyList<string> Roles);
public sealed record CreateUserRequest(string Username, string DisplayName, string? Email, string Password, IReadOnlyList<string>? Roles);
public sealed record UpdateUserRequest(string DisplayName, string? Email, bool IsActive, IReadOnlyList<string>? Roles);
public sealed record ResetPasswordRequest(string NewPassword);

public sealed record RoleDto(Guid Id, string Code, string Name, bool IsSystem, IReadOnlyList<string> Permissions);
public sealed record SaveRoleRequest(string Code, string Name, IReadOnlyList<string> Permissions);

public sealed record AuditEntryDto(long Id, DateTimeOffset At, Guid? UserId, string? Username, string Action,
                                   string? Entity, string? EntityId, string? DetailJson, string? Ip);
