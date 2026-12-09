using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Approvals.Contracts;

namespace NovaERP.Modules.Approvals;

/// <summary>Motor de aprobaciones: plantillas con condiciones y etapas, solicitudes, decisiones y bandeja del aprobador.</summary>
public sealed class ApprovalsModule : IModule
{
    public string Name => "Approvals";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("approvals", typeof(ApprovalsModule).Assembly, "NovaERP.Modules.Approvals.Migrations.Tenant"));
        services.AddSingleton(new ModulePermissions(Name, ApprovalsPermissions.All));
        services.AddSingleton<IApprovalGate, ApprovalGate>();
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in ApprovalsPermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Endpoints.Map(endpoints);
}
