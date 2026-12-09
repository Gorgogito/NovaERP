using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Platform;

/// <summary>Módulo Platform (Rebanada 1 lo llenará: tenants, usuarios, roles, series, monedas, auditoría).</summary>
public sealed class PlatformModule : IModule
{
    public string Name => "Platform";

    public void Register(IServiceCollection services, IConfiguration configuration) { }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/platform/info", () => new PlatformInfo(Name, "0.1.0"))
                 .WithName("PlatformInfo");
    }
}
