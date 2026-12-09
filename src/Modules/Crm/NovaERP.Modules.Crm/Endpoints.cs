using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NovaERP.Modules.Crm.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Crm;

internal static partial class Endpoints
{
    private static IResult Problem(int status, string m) => Results.Problem(m, statusCode: status);
    [GeneratedRegex("^[A-Z]{3}$")] private static partial Regex Currency();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex Email();

    internal static string? Validate(SaveOpportunityRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Length > 200) return "Título inválido.";
        if (r.PartnerId is null && string.IsNullOrWhiteSpace(r.ProspectName)) return "Indique un socio existente o el nombre del prospecto.";
        if (r.ProspectName is { Length: > 250 } || r.ContactName is { Length: > 200 } || r.ContactPhone is { Length: > 40 } || r.Source is { Length: > 100 } || r.Notes is { Length: > 2000 }) return "Algún dato supera la longitud permitida.";
        if (r.ContactEmail is not null && (r.ContactEmail.Length > 200 || !Email().IsMatch(r.ContactEmail))) return "Correo inválido.";
        if (r.Amount < 0 || decimal.Round(r.Amount, 2) != r.Amount) return "Importe inválido (no negativo, 2 decimales).";
        if (r.CurrencyCode is not null && !Currency().IsMatch(r.CurrencyCode)) return "Moneda inválida.";
        return null;
    }

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/crm");

        g.MapGet("/stages", (HttpContext ctx, ITenantDatabase db) => db.RunAsync(ctx, async c => Results.Ok(await Store.StagesAsync(c, ctx.RequestAborted)))).RequireAuthorization(CrmPermissions.Read);
        g.MapGet("/pipeline", (HttpContext ctx, ITenantDatabase db) => db.RunAsync(ctx, async c => Results.Ok(await Store.PipelineAsync(c, ctx.RequestAborted)))).RequireAuthorization(CrmPermissions.Read);

        g.MapGet("/opportunities", (HttpContext ctx, ITenantDatabase db, string? q, string? stage, string? status, Guid? owner, string? before, int? take) =>
            db.RunAsync(ctx, async c => status is not (null or "open" or "won" or "lost") ? Problem(400, "Estado inválido (open, won, lost).")
                : Results.Ok(await Store.ListAsync(c, q, stage, status, owner, before, take ?? 50, ctx.RequestAborted)))).RequireAuthorization(CrmPermissions.Read);

        g.MapGet("/opportunities/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => await Store.GetAsync(c, id, null, ctx.RequestAborted) is { } o ? Results.Ok(o) : Results.NotFound())).RequireAuthorization(CrmPermissions.Read);

        g.MapPost("/opportunities", (SaveOpportunityRequest r, HttpContext ctx, ITenantDatabase db, IPartnerLookup partners, INumberSeries numbering, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (Validate(r) is { } why) return Problem(400, why);
                var name = r.ProspectName?.Trim() ?? "";
                if (r.PartnerId is { } pid)
                {
                    name = await partners.ActiveNameAsync(c, pid, ct) ?? "";
                    if (name == "") return Problem(400, "El socio no existe o está inactivo.");
                }
                await using var tx = await c.BeginTransactionAsync(ct);
                await numbering.EnsureAsync(c, tx, "crm.opportunity", "OP", ct);
                var number = (await numbering.NextAsync(c, tx, "crm.opportunity", "OP", ct)).Formatted;
                var id = Guid.NewGuid();
                await Store.InsertAsync(c, tx, id, number, r, name, r.OwnerUserId ?? CurrentUser.Id(ctx), CurrentUser.Username(ctx), ct);
                await audit.WriteAsync(c, tx, ctx, "opportunity.create", "opportunity", id.ToString(), new { number, r.Title, r.Amount }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/crm/opportunities/{id}", await Store.GetAsync(c, id, null, ct));
            })).RequireAuthorization(CrmPermissions.Manage);

        g.MapPut("/opportunities/{id:guid}", (Guid id, SaveOpportunityRequest r, HttpContext ctx, ITenantDatabase db, IPartnerLookup partners, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (Validate(r) is { } why) return Problem(400, why);
                var name = r.ProspectName?.Trim() ?? "";
                if (r.PartnerId is { } pid)
                {
                    name = await partners.ActiveNameAsync(c, pid, ct) ?? "";
                    if (name == "") return Problem(400, "El socio no existe o está inactivo.");
                }
                await using var tx = await c.BeginTransactionAsync(ct);
                var stageCode = await Store.LockStageAsync(c, tx, id, ct);
                if (stageCode is null) return Results.NotFound();
                var stage = await Store.StageAsync(c, tx, stageCode, ct);
                if (stage!.IsWon || stage.IsLost) return Problem(409, "Una oportunidad cerrada no se edita; reábrala primero.");
                await Store.UpdateAsync(c, tx, id, r, name, r.OwnerUserId ?? CurrentUser.Id(ctx), ct);
                await audit.WriteAsync(c, tx, ctx, "opportunity.update", "opportunity", id.ToString(), new { r.Title, r.Amount }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.GetAsync(c, id, null, ct));
            })).RequireAuthorization(CrmPermissions.Manage);

        g.MapPost("/opportunities/{id:guid}/stage", (Guid id, MoveStageRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var from = await Store.LockStageAsync(c, tx, id, ct);
                if (from is null) return Results.NotFound();
                var to = await Store.StageAsync(c, tx, r.StageCode ?? "", ct);
                if (to is null) return Problem(400, "Etapa inexistente.");
                if (to.Code == from) return Problem(409, "La oportunidad ya está en esa etapa.");
                if (to.IsLost && string.IsNullOrWhiteSpace(r.LostReason)) return Problem(400, "Indique el motivo de pérdida.");
                if (r.LostReason is { Length: > 500 }) return Problem(400, "Motivo demasiado largo.");
                await Store.MoveAsync(c, tx, id, from, to, r.LostReason, CurrentUser.Username(ctx), ct);
                await audit.WriteAsync(c, tx, ctx, "opportunity.stage", "opportunity", id.ToString(), new { from, to = to.Code, r.LostReason }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.GetAsync(c, id, null, ct));
            })).RequireAuthorization(CrmPermissions.Manage);

        g.MapPost("/opportunities/{id:guid}/activities", (Guid id, SaveActivityRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (!ActivityKinds.All.Contains(r.Kind)) return Problem(400, $"Tipo inválido. Use: {string.Join(", ", ActivityKinds.All)}.");
                if (string.IsNullOrWhiteSpace(r.Subject) || r.Subject.Length > 200 || r.Notes is { Length: > 2000 }) return Problem(400, "Asunto o notas inválidos.");
                await using var tx = await c.BeginTransactionAsync(ct);
                if (!await Store.AddActivityAsync(c, tx, id, r, ct)) return Results.NotFound();
                await audit.WriteAsync(c, tx, ctx, "opportunity.activity_add", "opportunity", id.ToString(), new { r.Kind, r.Subject }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/crm/opportunities/{id}", await Store.GetAsync(c, id, null, ct));
            })).RequireAuthorization(CrmPermissions.Manage);

        g.MapPost("/opportunities/{id:guid}/activities/{activityId:guid}/done", (Guid id, Guid activityId, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                if (!await Store.CompleteActivityAsync(c, tx, id, activityId, ct)) return Results.NotFound();
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.GetAsync(c, id, null, ct));
            })).RequireAuthorization(CrmPermissions.Manage);
    }
}
