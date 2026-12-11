using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Purchasing.Contracts;

namespace NovaERP.Modules.Purchasing;

/// <summary>Compras: orden de compra (con aprobaciones) → recepción en almacén → factura del proveedor, con sus asientos.</summary>
public sealed class PurchasingModule : IModule
{
    public string Name => "Purchasing";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("purchasing", typeof(PurchasingModule).Assembly, "NovaERP.Modules.Purchasing.Migrations.Tenant"));
        services.AddSingleton(new ModulePermissions(Name, PurchasingPermissions.All));
        services.AddSingleton<IPurchaseRegister, PurchaseRegister>();
        services.AddSingleton<NovaERP.Modules.Treasury.Contracts.IImportRegistry, ImportRegistry>();
        services.AddSingleton<NovaERP.Modules.Inventory.Contracts.IStockDocumentSource, PurchasingStockDocuments>();
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in PurchasingPermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Endpoints.Map(endpoints);
}
