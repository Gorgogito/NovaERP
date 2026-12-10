using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Accounting.Journal;

namespace NovaERP.Modules.Accounting;

/// <summary>Módulo de contabilidad: plan de cuentas (PCGE), periodos, asientos de partida doble, mayor y balance de comprobación.</summary>
public sealed class AccountingModule : IModule
{
    public string Name => "Accounting";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("accounting", typeof(AccountingModule).Assembly, "NovaERP.Modules.Accounting.Migrations.Tenant"));
        services.AddSingleton(new ModulePermissions(Name, AccountingPermissions.All));
        services.AddSingleton<JournalService>();
        services.AddSingleton<IAccountingBooks, Reports.AccountingBooks>();
        services.AddSingleton<IJournalPosting>(sp => sp.GetRequiredService<JournalService>());
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in AccountingPermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => AccountingEndpoints.Map(endpoints);
}
