namespace NovaERP.Modules.Platform.Contracts;

/// <summary>Contrato público del módulo Platform: lo único que otros módulos pueden conocer.</summary>
public sealed record PlatformInfo(string Module, string Version);

public sealed record CreateTenantRequest(string Slug, string Name);

public sealed record TenantSummary(string Slug, string Name, string Status, DateTimeOffset CreatedAt);
