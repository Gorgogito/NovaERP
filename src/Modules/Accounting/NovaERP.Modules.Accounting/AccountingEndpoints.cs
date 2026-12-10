using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovaERP.Modules.Accounting.Chart;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Accounting.Journal;
using NovaERP.Modules.Accounting.Reports;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.BuildingBlocks;

namespace NovaERP.Modules.Accounting;

internal static partial class AccountingEndpoints
{
    [GeneratedRegex("^[0-9]{2,12}$")] private static partial Regex CodeRx();
    private static IResult Problem(int status, string m) => Results.Problem(m, statusCode: status);

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/accounting");

        // ---------- plan de cuentas ----------
        g.MapGet("/accounts", (HttpContext ctx, ITenantDatabase db, string? q, bool? onlyActive) =>
            db.RunAsync(ctx, async c => Results.Ok(await ChartStore.ListAsync(c, q, onlyActive ?? false, ctx.RequestAborted)))).RequireAuthorization(AccountingPermissions.AccountsRead);

        g.MapPost("/accounts", (CreateAccountRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (!CodeRx().IsMatch(r.Code ?? "")) return Problem(400, "Código inválido (2 a 12 dígitos).");
                if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 200) return Problem(400, "Nombre inválido.");
                if (r.Nature is not ("debit" or "credit")) return Problem(400, "Naturaleza inválida (debit o credit).");
                await using var tx = await c.BeginTransactionAsync(ct);
                var parent = await ChartStore.ParentOfAsync(c, tx, r.Code!, ct);
                if (r.Code!.Length > 2 && parent is null) return Problem(400, "Cree primero la cuenta de 2 dígitos de la que depende.");
                if (parent is { IsPosting: true }) return Problem(409, $"La cuenta {parent.Code} admite asientos; no puede tener subcuentas.");
                try { await ChartStore.InsertAsync(c, tx, new(r.Code, r.Name, r.Nature, r.IsPosting, true), ct); }
                catch (PostgresException e) when (e.SqlState == "23505") { return Problem(409, "Ya existe esa cuenta."); }
                await audit.WriteAsync(c, tx, ctx, "account.create", "account", r.Code, new { r.Name, r.Nature, r.IsPosting }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/accounting/accounts/{r.Code}", await ChartStore.GetAsync(c, r.Code, ct));
            })).RequireAuthorization(AccountingPermissions.AccountsManage);

        g.MapPut("/accounts/{code}", (string code, UpdateAccountRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                if (!CodeRx().IsMatch(code)) return Problem(400, "Código inválido.");
                if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 200) return Problem(400, "Nombre inválido.");
                await using var tx = await c.BeginTransactionAsync(ct);
                if (!await ChartStore.UpdateAsync(c, tx, code, r, ct)) return Results.NotFound();
                await audit.WriteAsync(c, tx, ctx, "account.update", "account", code, new { r.Name, r.IsActive }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await ChartStore.GetAsync(c, code, ct));
            })).RequireAuthorization(AccountingPermissions.AccountsManage);

        g.MapPost("/accounts/load-template", (HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var res = await ChartStore.LoadTemplateAsync(c, tx, ct);
                await audit.WriteAsync(c, tx, ctx, "account.load_template", "account", null, res, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(res);
            })).RequireAuthorization(AccountingPermissions.AccountsManage);

        MapDestinations(g);

        // ---------- periodos ----------
        g.MapGet("/periods", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c =>
            {
                await using var cmd = new NpgsqlCommand("select year, month, status from accounting.periods order by year desc, month desc", c);
                await using var r = await cmd.ExecuteReaderAsync(ctx.RequestAborted);
                var l = new List<PeriodDto>();
                while (await r.ReadAsync(ctx.RequestAborted)) l.Add(new(r.GetInt32(0), r.GetInt32(1), r.GetString(2)));
                return Results.Ok(l);
            })).RequireAuthorization(AccountingPermissions.EntriesRead);

        g.MapPost("/periods/{year:int}/{month:int}/close", (int year, int month, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) => SetPeriod(year, month, true, ctx, db, audit))
            .RequireAuthorization(AccountingPermissions.PeriodsManage);
        g.MapPost("/periods/{year:int}/{month:int}/reopen", (int year, int month, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) => SetPeriod(year, month, false, ctx, db, audit))
            .RequireAuthorization(AccountingPermissions.PeriodsManage);

        // ---------- asientos ----------
        g.MapGet("/entries", (HttpContext ctx, ITenantDatabase db, DateOnly? from, DateOnly? to, string? before, int? take) =>
            db.RunAsync(ctx, async c => Results.Ok(await JournalQueries.ListAsync(c, from, to, before, take ?? 50, ctx.RequestAborted)))).RequireAuthorization(AccountingPermissions.EntriesRead);

        g.MapGet("/entries/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => await JournalQueries.GetAsync(c, id, null, ctx.RequestAborted) is { } e ? Results.Ok(e) : Results.NotFound())).RequireAuthorization(AccountingPermissions.EntriesRead);

        g.MapPost("/entries", (CreateEntryRequest r, HttpContext ctx, ITenantDatabase db, JournalService svc, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var res = await svc.PostAsync(c, tx, new(r.Date, r.Description ?? "", "manual", r.Reference, r.Lines ?? []), CurrentUser.Id(ctx), ct);
                if (!res.Ok) return Problem(400, res.Error!);
                await audit.WriteAsync(c, tx, ctx, "journal.post", "journal_entry", res.Entry!.Id.ToString(), new { number = res.Entry.Number, date = r.Date }, ct);
                try { await tx.CommitAsync(ct); }
                catch (PostgresException e) when (e.SqlState == "23514") { return Problem(400, e.MessageText); }   // respaldo de la base (no debería ocurrir)
                return Results.Created($"/api/accounting/entries/{res.Entry.Id}", await JournalQueries.GetAsync(c, res.Entry.Id, null, ct));
            })).RequireAuthorization(AccountingPermissions.EntriesPost);

        g.MapPost("/entries/{id:guid}/reverse", (Guid id, ReverseEntryRequest r, HttpContext ctx, ITenantDatabase db, JournalService svc, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var (res, msg, status) = await svc.ReverseAsync(c, tx, id, r.Date ?? PeruTime.Today, r.Reason, CurrentUser.Id(ctx), ct);
                if (status == 404) return Results.NotFound();
                if (status != 201) return Problem(status, msg ?? "No se pudo revertir.");
                await audit.WriteAsync(c, tx, ctx, "journal.reverse", "journal_entry", id.ToString(), new { reversal = res!.Entry!.Number, r.Reason }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/accounting/entries/{res.Entry.Id}", await JournalQueries.GetAsync(c, res.Entry.Id, null, ct));
            })).RequireAuthorization(AccountingPermissions.EntriesPost);

        // ---------- reportes ----------
        g.MapGet("/reports/ledger", (HttpContext ctx, ITenantDatabase db, string account, DateOnly from, DateOnly to) =>
            db.RunAsync(ctx, async c =>
            {
                if (!CodeRx().IsMatch(account)) return Problem(400, "Cuenta inválida.");
                if (to < from) return Problem(400, "El rango de fechas es inválido.");
                return await ReportQueries.LedgerAsync(c, account, from, to, ctx.RequestAborted) is { } l ? Results.Ok(l) : Results.NotFound();
            })).RequireAuthorization(AccountingPermissions.ReportsRead);

        g.MapGet("/reports/income-statement", (HttpContext ctx, ITenantDatabase db, DateOnly from, DateOnly to) =>
            db.RunAsync(ctx, async c => to < from ? Problem(400, "El rango de fechas es inválido.") : Results.Ok(await ReportQueries.IncomeStatementAsync(c, from, to, ctx.RequestAborted))))
            .RequireAuthorization(AccountingPermissions.ReportsRead);

        g.MapGet("/reports/balance-sheet", (HttpContext ctx, ITenantDatabase db, DateOnly asOf) =>
            db.RunAsync(ctx, async c => Results.Ok(await ReportQueries.BalanceSheetAsync(c, asOf, ctx.RequestAborted)))).RequireAuthorization(AccountingPermissions.ReportsRead);

        g.MapGet("/reports/trial-balance", (HttpContext ctx, ITenantDatabase db, DateOnly from, DateOnly to) =>
            db.RunAsync(ctx, async c => to < from ? Problem(400, "El rango de fechas es inválido.") : Results.Ok(await ReportQueries.TrialBalanceAsync(c, from, to, ctx.RequestAborted))))
            .RequireAuthorization(AccountingPermissions.ReportsRead);
    }

    private static Task<IResult> SetPeriod(int year, int month, bool close, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
        db.RunAsync(ctx, async c =>
        {
            var ct = ctx.RequestAborted;
            if (year is < 2000 or > 2100 || month is < 1 or > 12) return Problem(400, "Periodo inválido.");
            if (close)
            {
                var blockers = new List<string>();
                foreach (var guard in ctx.RequestServices.GetServices<IPeriodCloseGuard>()) blockers.AddRange(await guard.BlockersAsync(c, year, month, ct));
                if (blockers.Count > 0) return Problem(409, "No se puede cerrar el periodo. " + string.Join(" ", blockers.Take(10)));
            }
            await using var tx = await c.BeginTransactionAsync(ct);
            await using (var ins = new NpgsqlCommand("insert into accounting.periods(year, month) values (@y, @m) on conflict do nothing", c, tx))
            {
                ins.Parameters.AddWithValue("y", year); ins.Parameters.AddWithValue("m", month);
                await ins.ExecuteNonQueryAsync(ct);
            }
            await using (var upd = new NpgsqlCommand("update accounting.periods set status = @s, closed_at = case when @cl then now() end, closed_by = case when @cl then @u end where year = @y and month = @m", c, tx))
            {
                upd.Parameters.AddWithValue("s", close ? "closed" : "open"); upd.Parameters.AddWithValue("cl", close);
                upd.Parameters.AddWithValue("u", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
                upd.Parameters.AddWithValue("y", year); upd.Parameters.AddWithValue("m", month);
                await upd.ExecuteNonQueryAsync(ct);
            }
            await audit.WriteAsync(c, tx, ctx, close ? "period.close" : "period.reopen", "period", $"{year}-{month:00}", null, ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new PeriodDto(year, month, close ? "closed" : "open"));
        });
}
