using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Platform.Identity;
using NovaERP.Modules.Platform.Settings;
using NovaERP.Modules.Platform.Udf;
using NovaERP.Modules.Platform.Tenancy;

namespace NovaERP.Modules.Platform;

/// <summary>Módulo Platform: clientes (tenants), identidad, permisos, auditoría, series, monedas, parámetros, campos de usuario.</summary>
public sealed class PlatformModule : IModule
{
    public string Name => "Platform";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        // Autenticación: siempre registrada; si no hay clave JWT válida, ningún token puede validarse ni emitirse.
        var jwt = JwtOptions.From(configuration);
        services.AddSingleton(jwt);
        services.AddSingleton<TokenService>();
        services.AddSingleton<PasswordService>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o => { o.TokenValidationParameters = jwt.Validation(); o.MapInboundClaims = false; });
        services.AddAuthorizationBuilder()
            .AddPolicies(PlatformPermissions.All);
        // Platform aporta sus propios scripts; los demás módulos agregan los suyos después (el orden de registro importa).
        services.AddSingleton(new TenantMigrationSet("platform", typeof(PlatformModule).Assembly, "NovaERP.Modules.Platform.Migrations.Tenant"));
        services.AddSingleton<PermissionCatalog>();
        services.AddSingleton<ITenantDatabase, TenantDatabase>();
        services.AddSingleton<IAuditWriter, AuditWriter>();
        services.AddSingleton<IUserDirectory, UserDirectory>();
        services.AddSingleton<IParameters, ParametersReader>();
        services.AddSingleton<IExchangeRates, NovaERP.Modules.Platform.Settings.ExchangeRates>();
        services.AddSingleton<ITaxRegistry, Settings.TaxRegistry>();

        var control = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(control)) return; // sin base de datos: solo endpoints básicos
        services.AddSingleton(new TenantDirectory(control));
        services.AddSingleton<TenantConnections>();
        services.AddSingleton<TenantProvisioner>();
        services.AddSingleton<AuthService>();
        services.AddSingleton<INumberSeries, NumberSeriesService>();
        services.AddSingleton<IUdfValidator, UdfValidator>();
    }

    public async Task OnStartupAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var dir = services.GetService<TenantDirectory>();
        if (dir is null) return;
        await dir.MigrateAsync(ct);
        // Actualiza el esquema de los clientes existentes (p. ej. tras instalar un módulo nuevo).
        var prov = services.GetRequiredService<TenantProvisioner>();
        foreach (var t in await dir.ListAsync(ct))
            if (t.Status == TenantStatus.Active) await prov.MigrateTenantAsync(dir.TenantConnectionString(t), ct);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        IdentityEndpoints.Map(endpoints);
        SettingsEndpoints.Map(endpoints);
        UdfEndpoints.Map(endpoints);

        endpoints.MapGet("/api/platform/info", () => new PlatformInfo(Name, "0.1.0")).WithName("PlatformInfo");

        // Administración de clientes: protegida por una clave de operador (Provisioning:AdminKey).
        // Si la clave no está configurada, estos endpoints quedan deshabilitados (seguro por defecto).
        var admin = endpoints.MapGroup("/api/admin/tenants").AddEndpointFilter(AdminKeyFilter);

        admin.MapGet("/", async (TenantDirectory dir, CancellationToken ct) =>
            Results.Ok((await dir.ListAsync(ct)).Select(t => new TenantSummary(t.Slug, t.Name, t.Status.ToString().ToLowerInvariant(), t.CreatedAt))));

        admin.MapPost("/", async (CreateTenantRequest req, TenantProvisioner prov, CancellationToken ct) =>
        {
            var (outcome, tenant) = await prov.ProvisionAsync(req.Slug, req.Name, req.AdminUsername, req.AdminPassword, ct);
            return outcome switch
            {
                ProvisionOutcome.Created => Results.Created($"/api/admin/tenants/{tenant!.Slug}",
                    new TenantSummary(tenant.Slug, tenant.Name, "active", tenant.CreatedAt)),
                ProvisionOutcome.SlugInvalid => Results.Problem("Datos del cliente inválidos.", statusCode: 400),
                ProvisionOutcome.AlreadyExists => Results.Problem("Ya existe un cliente con ese identificador.", statusCode: 409),
                _ => Results.Problem("No se pudo aprovisionar el cliente.", statusCode: 500),
            };
        });
    }

    private static async ValueTask<object?> AdminKeyFilter(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var expected = ctx.HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Provisioning:AdminKey"];
        if (string.IsNullOrEmpty(expected))
            return Results.Problem("La administración de clientes está deshabilitada.", statusCode: 503);

        var provided = ctx.HttpContext.Request.Headers["X-Admin-Key"].ToString();
        // Comparación de tiempo constante (hash para igualar longitudes).
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        if (!CryptographicOperations.FixedTimeEquals(a, b)) return Results.Unauthorized();
        return await next(ctx);
    }
}
