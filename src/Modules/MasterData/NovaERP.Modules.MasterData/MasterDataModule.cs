using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.MasterData.Contracts;

namespace NovaERP.Modules.MasterData;

/// <summary>Datos maestros: socios de negocio (clientes/proveedores), artículos y unidades de medida.</summary>
public sealed class MasterDataModule : IModule
{
    public string Name => "MasterData";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("masterdata", typeof(MasterDataModule).Assembly, "NovaERP.Modules.MasterData.Migrations.Tenant"));
        services.AddSingleton(new ModulePermissions(Name, MasterDataPermissions.All));
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in MasterDataPermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Endpoints.Map(endpoints);
}
