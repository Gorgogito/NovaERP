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

// ---- Monedas y tipos de cambio ----
public sealed record CurrencyDto(string Code, string Name, string Symbol, int Decimals, bool IsLocal, bool IsActive);
public sealed record SaveCurrencyRequest(string Code, string Name, string Symbol, int Decimals, bool IsActive);
public sealed record ExchangeRateDto(string CurrencyCode, DateOnly RateDate, decimal Buy, decimal Sell, string Source);
public sealed record SaveExchangeRateRequest(string CurrencyCode, DateOnly RateDate, decimal Buy, decimal Sell, string? Source);

// ---- Series de numeración ----
public sealed record NumberSeriesDto(Guid Id, string DocumentType, string Code, long NextNumber, int Padding, bool IsActive);
public sealed record CreateNumberSeriesRequest(string DocumentType, string Code, long StartNumber, int? Padding);
public sealed record UpdateNumberSeriesRequest(long NextNumber, bool IsActive);

// ---- Parámetros con vigencia ----
public sealed record ParameterDto(string Key, DateOnly ValidFrom, string Value, string Source);
public sealed record SaveParameterRequest(string Key, DateOnly ValidFrom, string Value, string Source);

// ---- Campos definidos por el usuario ----
public sealed record UdfDefinitionDto(Guid Id, string Entity, string Key, string Label, string DataType, bool Required,
                                      IReadOnlyList<string>? Options, bool IsSearchable, bool IsActive, int SortOrder);
public sealed record CreateUdfRequest(string Entity, string Key, string Label, string DataType, bool Required,
                                      IReadOnlyList<string>? Options, bool IsSearchable, int SortOrder);
public sealed record UpdateUdfRequest(string Label, bool Required, IReadOnlyList<string>? Options, bool IsSearchable, bool IsActive, int SortOrder);
