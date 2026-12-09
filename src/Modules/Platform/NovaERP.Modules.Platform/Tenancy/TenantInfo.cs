namespace NovaERP.Modules.Platform.Tenancy;

internal enum TenantStatus { Provisioning, Active, Failed, Suspended }

internal sealed record TenantInfo(Guid Id, string Slug, string Name, string DatabaseName, TenantStatus Status, DateTimeOffset CreatedAt);
