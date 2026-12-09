using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Approvals.Contracts;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Approvals;

internal static class Endpoints
{
    private static IResult Problem(int status, string m) => Results.Problem(m, statusCode: status);

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/approvals");

        // ---------- plantillas ----------
        g.MapGet("/templates", (HttpContext ctx, ITenantDatabase db, string? documentType) =>
            db.RunAsync(ctx, async c => Results.Ok(await Store.TemplatesAsync(c, null, documentType, ctx.RequestAborted)))).RequireAuthorization(ApprovalsPermissions.Read);

        g.MapPost("/templates", (SaveTemplateRequest r, HttpContext ctx, ITenantDatabase db, IUserDirectory dir, IAuditWriter audit) =>
            db.RunAsync(ctx, async c => await SaveTemplate(null, r, ctx, c, dir, audit))).RequireAuthorization(ApprovalsPermissions.Manage);

        g.MapPut("/templates/{id:guid}", (Guid id, SaveTemplateRequest r, HttpContext ctx, ITenantDatabase db, IUserDirectory dir, IAuditWriter audit) =>
            db.RunAsync(ctx, async c => await SaveTemplate(id, r, ctx, c, dir, audit))).RequireAuthorization(ApprovalsPermissions.Manage);

        // ---------- solicitudes ----------
        g.MapGet("/requests", (HttpContext ctx, ITenantDatabase db, string? status, string? documentType, bool? mine, int? take) =>
            db.RunAsync(ctx, async c => Results.Ok(await Store.ListAsync(c, status, documentType, mine == true ? CurrentUser.Id(ctx) : null, take ?? 50, ctx.RequestAborted)))).RequireAuthorization(ApprovalsPermissions.Read);

        g.MapGet("/requests/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => await Store.DetailAsync(c, null, id, ctx.RequestAborted) is { } d ? Results.Ok(d) : Results.NotFound())).RequireAuthorization(ApprovalsPermissions.Read);

        // Bandeja: solicitudes pendientes cuya etapa actual puede decidir el usuario (y que no son suyas ni ha decidido ya).
        g.MapGet("/inbox", (HttpContext ctx, ITenantDatabase db, IUserDirectory dir) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var me = CurrentUser.Id(ctx); if (me is null) return Results.Unauthorized();
                var roles = await dir.RoleCodesOfAsync(c, me.Value, ct);
                var result = new List<RequestSummary>();
                foreach (var s in await Store.ListAsync(c, "pending", null, null, 200, ct))
                {
                    var d = await Store.DetailAsync(c, null, s.Id, ct);
                    var stage = d?.Stages.FirstOrDefault(x => x.Status == "pending");
                    if (stage is null) continue;
                    var author = s.RequestedByName is not null && s.RequestedByName == CurrentUser.Username(ctx);
                    if (!author && Rules.IsEligible(stage.Approvers, me.Value, roles) && !stage.Decisions.Any(x => x.Username == CurrentUser.Username(ctx))) result.Add(s);
                }
                return Results.Ok(result);
            })).RequireAuthorization(ApprovalsPermissions.Decide);

        g.MapPost("/requests/{id:guid}/decide", (Guid id, DecideRequest r, HttpContext ctx, ITenantDatabase db, IUserDirectory dir, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (r.Decision is not ("approve" or "reject")) return Problem(400, "Decisión inválida (approve o reject).");
                if (r.Decision == "reject" && string.IsNullOrWhiteSpace(r.Comment)) return Problem(400, "Rechazar exige un comentario.");
                if (r.Comment is { Length: > 1000 }) return Problem(400, "Comentario demasiado largo.");
                var me = CurrentUser.Id(ctx); var username = CurrentUser.Username(ctx);
                if (me is null || username is null) return Results.Unauthorized();

                await using var tx = await c.BeginTransactionAsync(ct);
                Guid? requester; string status;
                await using (var lk = new NpgsqlCommand("select requested_by, status from approvals.requests where id = @id for update", c, tx))
                {
                    lk.Parameters.AddWithValue("id", id);
                    await using var rd = await lk.ExecuteReaderAsync(ct);
                    if (!await rd.ReadAsync(ct)) return Results.NotFound();
                    requester = rd.IsDBNull(0) ? null : rd.GetGuid(0); status = rd.GetString(1);
                }
                if (status != "pending") return Problem(409, "La solicitud ya no está pendiente.");
                if (requester == me) return Problem(403, "No puede aprobar ni rechazar su propia solicitud.");

                var detail = (await Store.DetailAsync(c, tx, id, ct))!;
                var stage = detail.Stages.FirstOrDefault(s => s.Status == "pending");
                if (stage is null) return Problem(409, "La solicitud no tiene etapas pendientes.");
                var roles = await dir.RoleCodesOfAsync(c, me.Value, ct);
                if (!Rules.IsEligible(stage.Approvers, me.Value, roles)) return Problem(403, "No es aprobador de la etapa actual.");
                if (stage.Decisions.Any(d => d.Username == username)) return Problem(409, "Ya decidió en esta etapa.");

                await using (var ins = new NpgsqlCommand("insert into approvals.decisions(request_id, seq, user_id, username, decision, comment) values (@r, @s, @u, @n, @d, @c)", c, tx))
                {
                    ins.Parameters.AddWithValue("r", id); ins.Parameters.AddWithValue("s", stage.Seq); ins.Parameters.AddWithValue("u", me.Value); ins.Parameters.AddWithValue("n", username);
                    ins.Parameters.AddWithValue("d", r.Decision); ins.Parameters.AddWithValue("c", (object?)r.Comment?.Trim() ?? DBNull.Value);
                    await ins.ExecuteNonQueryAsync(ct);
                }
                var after = (await Store.DetailAsync(c, tx, id, ct))!;
                var newStatus = r.Decision == "reject" ? "rejected" : after.Stages.All(s => s.Status == "approved") ? "approved" : "pending";
                if (newStatus != "pending")
                {
                    await using var up = new NpgsqlCommand("update approvals.requests set status = @s, decided_at = now() where id = @id", c, tx);
                    up.Parameters.AddWithValue("s", newStatus); up.Parameters.AddWithValue("id", id);
                    await up.ExecuteNonQueryAsync(ct);
                }
                await audit.WriteAsync(c, tx, ctx, "approval.decide", "approval_request", id.ToString(), new { r.Decision, stage = stage.Seq, document = detail.Summary.DocumentNumber, result = newStatus }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.DetailAsync(c, null, id, ct));
            })).RequireAuthorization(ApprovalsPermissions.Decide);
    }

    private static async Task<IResult> SaveTemplate(Guid? id, SaveTemplateRequest r, HttpContext ctx, NpgsqlConnection c, IUserDirectory dir, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        if (Rules.ValidateTemplate(r) is { } why) return Problem(400, why);
        var users = r.Stages.SelectMany(s => s.Approvers).Where(a => a.StartsWith("user:")).Select(a => Guid.Parse(a[5..])).ToList();
        var roles = r.Stages.SelectMany(s => s.Approvers).Where(a => a.StartsWith("role:")).Select(a => a[5..].ToLowerInvariant()).ToList();
        var okUsers = await dir.ActiveUsersAsync(c, users, ct);
        if (users.Any(u => !okUsers.Contains(u))) return Problem(400, "Algún usuario aprobador no existe o está inactivo.");
        var okRoles = await dir.ExistingRolesAsync(c, roles, ct);
        if (roles.Any(x => !okRoles.Contains(x))) return Problem(400, "Algún rol aprobador no existe.");

        var tid = id ?? Guid.NewGuid();
        await using var tx = await c.BeginTransactionAsync(ct);
        if (id is not null && (await Store.TemplatesAsync(c, id, null, ct)).Count == 0) return Results.NotFound();
        await Store.SaveTemplateAsync(c, tx, tid, r, id is null, ct);
        await audit.WriteAsync(c, tx, ctx, id is null ? "approval_template.create" : "approval_template.update", "approval_template", tid.ToString(), new { r.DocumentType, r.Name, r.IsActive, r.AmountMin, r.AmountMax, r.DiscountMin, stages = r.Stages.Count }, ct);
        await tx.CommitAsync(ct);
        var saved = (await Store.TemplatesAsync(c, tid, null, ct)).Single();
        return id is null ? Results.Created($"/api/approvals/templates/{tid}", saved) : Results.Ok(saved);
    }
}
