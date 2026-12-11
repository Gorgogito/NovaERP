using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Sales.Contracts;

namespace NovaERP.Modules.Sales;

/// <summary>Ventas: cotización → pedido (con aprobaciones) → factura con salida de stock, costo de ventas y asiento contable.</summary>
public sealed class SalesModule : IModule
{
    public string Name => "Sales";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("sales", typeof(SalesModule).Assembly, "NovaERP.Modules.Sales.Migrations.Tenant"));
        services.AddSingleton(new ModulePermissions(Name, SalesPermissions.All));
        services.AddSingleton<NovaERP.Modules.EInvoicing.Contracts.IVoidingListener, SalesVoidingListener>();
        services.AddSingleton<ISalesRegister, SalesRegister>();
        services.AddSingleton<NovaERP.Modules.Inventory.Contracts.IStockDocumentSource, SalesStockDocuments>();
        services.AddScoped<NovaERP.Modules.Accounting.Contracts.IPeriodCloseGuard, SalesPeriodCloseGuard>();
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in SalesPermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Endpoints.Map(endpoints);
}
