using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.EInvoicing.Contracts;

namespace NovaERP.Modules.EInvoicing;

/// <summary>Facturación electrónica: XML UBL 2.1 firmado, envío al OSE (<see cref="IOseGateway"/>) y estado del comprobante.</summary>
public sealed class EInvoicingModule : IModule
{
    public string Name => "EInvoicing";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("einvoicing", typeof(EInvoicingModule).Assembly, "NovaERP.Modules.EInvoicing.Migrations.Tenant"));
        services.AddSingleton(new ModulePermissions(Name, EInvoicePermissions.All));
        services.AddSingleton<ICertificateProvider, ConfigCertificateProvider>();
        services.AddSingleton<ElectronicInvoicingService>();
        services.AddSingleton<IElectronicInvoicing>(sp => sp.GetRequiredService<ElectronicInvoicingService>());
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in EInvoicePermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Endpoints.Map(endpoints);
}
