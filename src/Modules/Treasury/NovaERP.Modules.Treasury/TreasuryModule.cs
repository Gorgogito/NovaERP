using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Treasury;

/// <summary>Tesorería: cuentas por cobrar y por pagar.</summary>
public sealed class TreasuryModule : IModule
{
    public string Name => "Treasury";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("treasury", typeof(TreasuryModule).Assembly, "NovaERP.Modules.Treasury.Migrations.Tenant"));
        services.AddSingleton<IOpenItems, OpenItems>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) { }
}
