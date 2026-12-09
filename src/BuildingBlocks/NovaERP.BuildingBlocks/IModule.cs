using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace NovaERP.BuildingBlocks;

/// <summary>
/// Contrato de un módulo del monolito modular. El host registra cada módulo explícitamente
/// (sin reflexión). Un módulo solo expone al resto su proyecto *.Contracts.
/// </summary>
public interface IModule
{
    string Name { get; }
    void Register(IServiceCollection services, IConfiguration configuration);
    void MapEndpoints(IEndpointRouteBuilder endpoints);

    /// <summary>Trabajo de arranque (p. ej. migrar la base de control). Se ejecuta una vez, antes de atender solicitudes.</summary>
    Task OnStartupAsync(IServiceProvider services, CancellationToken ct = default) => Task.CompletedTask;
}
