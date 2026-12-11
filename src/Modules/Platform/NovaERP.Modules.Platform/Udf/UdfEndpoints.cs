using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Platform.Audit;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Platform.Identity;
using NovaERP.Modules.Platform.Tenancy;

namespace NovaERP.Modules.Platform.Udf;

internal static partial class UdfEndpoints
{
    private static readonly string[] Types = ["text", "number", "date", "boolean", "list"];
    [GeneratedRegex("^[a-z][a-z0-9_.]{1,49}$")] private static partial Regex EntityName();
    [GeneratedRegex("^[a-z][a-z0-9_]{1,39}$")] private static partial Regex FieldKey();

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/udf", (HttpContext ctx, TenantConnections tc, string? entity, bool? onlyActive) =>
            IdentityEndpoints.Db(ctx, tc, async c => Results.Ok(await UdfStore.ListAsync(c, entity, onlyActive ?? false, ctx.RequestAborted))))
            .RequireAuthorization(PlatformPermissions.SettingsRead);

        // Las definiciones activas las necesita cualquiera que llene un formulario, aunque no tenga acceso a Configuración.
        app.MapGet("/api/udf/active/{entity}", (string entity, HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c => Results.Ok(await UdfStore.ActiveAsync(c, entity, ctx.RequestAborted))))
            .RequireAuthorization();

        app.MapPost("/api/udf", (CreateUdfRequest r, HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                if (!EntityName().IsMatch(r.Entity ?? "")) return Bad("Entidad inválida (minúsculas, dígitos, punto y guion bajo).");
                if (!FieldKey().IsMatch(r.Key ?? "")) return Bad("Clave inválida (minúscula inicial; minúsculas, dígitos y guion bajo; 2 a 40).");
                if (!Types.Contains(r.DataType)) return Bad($"Tipo inválido. Use: {string.Join(", ", Types)}.");
                if (string.IsNullOrWhiteSpace(r.Label) || r.Label.Length > 100) return Bad("Etiqueta inválida.");
                if (ValidateOptions(r.DataType, r.Options) is { } why) return Bad(why);

                var id = Guid.NewGuid();
                await using var tx = await c.BeginTransactionAsync(ctx.RequestAborted);
                try { await UdfStore.InsertAsync(c, tx, id, r, ctx.RequestAborted); }
                catch (PostgresException e) when (e.SqlState == "23505") { return IdentityEndpoints.Problem(409, "Ya existe un campo con esa clave en esa entidad."); }
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "udf.create", "udf", id.ToString(), new { r.Entity, r.Key, r.DataType, r.Required }, ctx.RequestAborted);
                await tx.CommitAsync(ctx.RequestAborted);
                return Results.Created($"/api/udf/{id}", await UdfStore.GetAsync(c, id, ctx.RequestAborted));
            })).RequireAuthorization(PlatformPermissions.SettingsManage);

        app.MapPut("/api/udf/{id:guid}", (Guid id, UpdateUdfRequest r, HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                var current = await UdfStore.GetAsync(c, id, ctx.RequestAborted);
                if (current is null) return Results.NotFound();
                if (string.IsNullOrWhiteSpace(r.Label) || r.Label.Length > 100) return Bad("Etiqueta inválida.");
                if (ValidateOptions(current.DataType, r.Options) is { } why) return Bad(why);
                await using var tx = await c.BeginTransactionAsync(ctx.RequestAborted);
                await UdfStore.UpdateAsync(c, tx, id, r, ctx.RequestAborted);
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "udf.update", "udf", id.ToString(), new { r.Label, r.Required, r.IsActive, r.IsSearchable }, ctx.RequestAborted);
                await tx.CommitAsync(ctx.RequestAborted);
                return Results.Ok(await UdfStore.GetAsync(c, id, ctx.RequestAborted));
            })).RequireAuthorization(PlatformPermissions.SettingsManage);
    }

    private static IResult Bad(string m) => IdentityEndpoints.Problem(400, m);

    private static string? ValidateOptions(string type, IReadOnlyList<string>? options)
    {
        if (type != "list") return options is { Count: > 0 } ? "Solo los campos de tipo lista admiten opciones." : null;
        if (options is null || options.Count == 0) return "Un campo de lista requiere al menos una opción.";
        if (options.Count > 200 || options.Any(o => string.IsNullOrWhiteSpace(o) || o.Length > 100)) return "Opciones inválidas (máx. 200, hasta 100 caracteres cada una).";
        if (options.Select(o => o.Trim()).Distinct().Count() != options.Count) return "Las opciones no pueden repetirse.";
        return null;
    }
}
