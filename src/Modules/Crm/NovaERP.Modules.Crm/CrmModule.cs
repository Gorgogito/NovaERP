using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Crm.Contracts;

namespace NovaERP.Modules.Crm;

/// <summary>CRM: oportunidades con embudo de ventas, historial de etapas y actividades.</summary>
public sealed class CrmModule : IModule
{
    public string Name => "Crm";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("crm", typeof(CrmModule).Assembly, "NovaERP.Modules.Crm.Migrations.Tenant"));
        services.AddSingleton(new ModulePermissions(Name, CrmPermissions.All));
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in CrmPermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Endpoints.Map(endpoints);
}
