using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Inventory.Contracts;

namespace NovaERP.Modules.Inventory;

/// <summary>Inventario: almacenes, movimientos (entrada, salida, traslado, ajuste), kardex y costeo por promedio ponderado.</summary>
public sealed class InventoryModule : IModule
{
    public string Name => "Inventory";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("inventory", typeof(InventoryModule).Assembly, "NovaERP.Modules.Inventory.Migrations.Tenant"));
        services.AddSingleton(new ModulePermissions(Name, InventoryPermissions.All));
        services.AddSingleton<ICostingStrategy, WeightedAverageCosting>();     // único método implementado; ver ADR 0012
        services.AddSingleton<InventoryService>();
        services.AddSingleton<IStockBook, StockBook>();
        services.AddSingleton<IInventoryPosting>(sp => sp.GetRequiredService<InventoryService>());
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in InventoryPermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Endpoints.Map(endpoints);
}
