using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Treasury;

/// <summary>Tesorería: cuentas por cobrar y por pagar, caja y bancos, cobros y pagos.</summary>
public sealed class TreasuryModule : IModule
{
    public string Name => "Treasury";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("treasury", typeof(TreasuryModule).Assembly, "NovaERP.Modules.Treasury.Migrations.Tenant"));
        services.AddSingleton<IOpenItems, OpenItems>();
        services.AddSingleton<NovaERP.Modules.EInvoicing.Contracts.IVoidingListener, TreasuryVoidingListener>();
        services.AddSingleton(new ModulePermissions(Name, TreasuryPermissions.All));
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in TreasuryPermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Endpoints.Map(endpoints);
}
