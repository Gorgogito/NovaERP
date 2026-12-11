using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;

namespace NovaERP.Modules.Books;

public static class BooksPermissions
{
    public const string Read = "books.read", Generate = "books.generate";
    public static readonly IReadOnlyList<string> All = [Read, Generate];
}

/// <summary>Libros electrónicos: PLE 5.1, 5.3, 6.1, 12.1 y 13.1, y archivos de reemplazo del SIRE (ventas y compras).</summary>
public sealed class BooksModule : IModule
{
    public string Name => "Books";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("books", typeof(BooksModule).Assembly, "NovaERP.Modules.Books.Migrations.Tenant"));
        services.AddSingleton(new ModulePermissions(Name, BooksPermissions.All));
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in BooksPermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Endpoints.Map(endpoints);
}
