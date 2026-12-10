using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Accounting.Journal;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Accounting;

/// <summary>
/// Asientos de destino del elemento 9 (docs/contabilidad/criterios-contables.md, A3.11): por cada gasto por naturaleza del mes,
/// cargo a la cuenta de destino y abono a la 79. Se generan por lote; para rehacerlos se revierte primero el del mes.
/// </summary>
internal static partial class AccountingEndpoints
{
    private const string DestinationSource = "accounting.destination", ChargeAccount = "79";
    [GeneratedRegex("^6[2-8][0-9]{0,10}$")] private static partial Regex NaturePrefix();

    private static void MapDestinations(RouteGroupBuilder g)
    {
        g.MapGet("/destinations", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(await RulesAsync(c, null, ctx.RequestAborted)))).RequireAuthorization(AccountingPermissions.EntriesRead);

        // Reemplaza el reparto de un prefijo; sin cuentas, lo elimina.
        g.MapPut("/destinations", (DestinationRule r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var prefix = r.SourcePrefix?.Trim() ?? "";
                var shares = r.Shares ?? [];
                if (!NaturePrefix().IsMatch(prefix)) return Problem(400, "El prefijo debe ser de un gasto por naturaleza (62 a 68).");
                if (shares.Count > 0 && (shares.Sum(s => s.Percent) != 100m || shares.Any(s => s.Percent <= 0 || decimal.Round(s.Percent, 2) != s.Percent)))
                    return Problem(400, "Los porcentajes deben ser positivos, con hasta 2 decimales, y sumar 100.");
                if (shares.Select(s => s.TargetCode).Distinct().Count() != shares.Count || shares.Any(s => s.TargetCode is null || !s.TargetCode.StartsWith('9')))
                    return Problem(400, "Las cuentas de destino deben ser de la clase 9 y no repetirse.");
                await using var tx = await c.BeginTransactionAsync(ct);
                await using (var del = new NpgsqlCommand("delete from accounting.destination_rules where source_prefix = @p", c, tx))
                { del.Parameters.AddWithValue("p", prefix); await del.ExecuteNonQueryAsync(ct); }
                foreach (var s in shares)
                {
                    await using var ins = new NpgsqlCommand("insert into accounting.destination_rules(source_prefix, target_code, percent) select @p, code, @pc from accounting.accounts where code = @t and is_posting and is_active", c, tx);
                    ins.Parameters.AddWithValue("p", prefix); ins.Parameters.AddWithValue("t", s.TargetCode); ins.Parameters.AddWithValue("pc", s.Percent);
                    if (await ins.ExecuteNonQueryAsync(ct) == 0) return Problem(400, $"La cuenta {s.TargetCode} no existe, está inactiva o no admite asientos.");
                }
                await audit.WriteAsync(c, tx, ctx, "accounting.destination_rule", "destination_rule", prefix, new { shares }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await RulesAsync(c, null, ct));
            })).RequireAuthorization(AccountingPermissions.AccountsManage);

        g.MapPost("/periods/{year:int}/{month:int}/destinations", (int year, int month, HttpContext ctx, ITenantDatabase db, JournalService svc, IAuditWriter audit) =>
            db.RunAsync(ctx, c => GenerateDestinations(year, month, ctx, c, svc, audit))).RequireAuthorization(AccountingPermissions.EntriesPost);
    }

    private static async Task<IReadOnlyList<DestinationRule>> RulesAsync(NpgsqlConnection c, NpgsqlTransaction? tx, CancellationToken ct)
    {
        var rows = new List<(string Prefix, DestinationShare Share)>();
        await using (var q = new NpgsqlCommand("select source_prefix, target_code, percent from accounting.destination_rules order by source_prefix, target_code", c, tx))
        await using (var r = await q.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) rows.Add((r.GetString(0), new(r.GetString(1), r.GetDecimal(2))));
        return rows.GroupBy(x => x.Prefix).Select(g => new DestinationRule(g.Key, g.Select(x => x.Share).ToList())).ToList();
    }

    private static async Task<IResult> GenerateDestinations(int year, int month, HttpContext ctx, NpgsqlConnection c, JournalService svc, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        if (year is < 2000 or > 2100 || month is < 1 or > 12) return Problem(400, "Periodo inválido.");
        var from = new DateOnly(year, month, 1);
        if (from > PeruTime.Today) return Problem(400, "El mes aún no empieza.");
        var period = $"{year}-{month:00}";

        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var lk = new NpgsqlCommand("select pg_advisory_xact_lock(hashtext('accounting.destinations'))", c, tx)) await lk.ExecuteNonQueryAsync(ct);
        await using (var q = new NpgsqlCommand("""
            select number from accounting.journal_entries e where source_type = @s and source_ref = @p
              and not exists (select 1 from accounting.journal_entries x where x.reverses_id = e.id)
            """, c, tx))
        {
            q.Parameters.AddWithValue("s", DestinationSource); q.Parameters.AddWithValue("p", period);
            if (await q.ExecuteScalarAsync(ct) is string live) return Problem(409, $"El mes ya tiene su asiento de destino ({live}): reviértalo para rehacerlo.");
        }
        var rules = await RulesAsync(c, tx, ct);
        if (rules.Count == 0) return Problem(409, "Defina primero el reparto de las cuentas de gasto.");

        var balances = new List<(string Code, decimal Net)>();
        await using (var q = new NpgsqlCommand("""
            select l.account_code, sum(l.debit - l.credit) from accounting.journal_lines l join accounting.journal_entries e on e.id = l.entry_id
            where e.year = @y and e.month = @m and left(l.account_code, 2) between '62' and '68' group by l.account_code order by l.account_code
            """, c, tx))
        {
            q.Parameters.AddWithValue("y", year); q.Parameters.AddWithValue("m", month);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) balances.Add((r.GetString(0), r.GetDecimal(1)));
        }

        // Cada cuenta usa la regla de su prefijo más largo; la última parte absorbe el redondeo.
        var targets = new SortedDictionary<string, decimal>(StringComparer.Ordinal);
        var unmapped = new List<string>();
        foreach (var (code, net) in balances.Where(b => b.Net != 0))
        {
            var rule = rules.Where(r => code.StartsWith(r.SourcePrefix, StringComparison.Ordinal)).MaxBy(r => r.SourcePrefix.Length);
            if (rule is null) { unmapped.Add(code); continue; }
            var left = net;
            for (var i = 0; i < rule.Shares.Count; i++)
            {
                var part = i == rule.Shares.Count - 1 ? left : decimal.Round(net * rule.Shares[i].Percent / 100m, 2, MidpointRounding.AwayFromZero);
                left -= part;
                targets[rule.Shares[i].TargetCode] = targets.GetValueOrDefault(rule.Shares[i].TargetCode) + part;
            }
        }
        // Un destino incompleto no sirve: se pide completar las reglas.
        if (unmapped.Count > 0) return Problem(409, $"Falta el reparto de las cuentas: {string.Join(", ", unmapped.Take(10))}.");

        var lines = targets.Where(t => t.Value != 0).Select(t => new JournalLineDraft(t.Key, Math.Max(t.Value, 0), Math.Max(-t.Value, 0), $"Destino de {period}")).ToList();
        if (lines.Count == 0) return Problem(409, "El mes no tiene gastos por destinar.");
        var total = targets.Values.Sum();
        if (total != 0) lines.Add(new(ChargeAccount, Math.Max(-total, 0), Math.Max(total, 0), $"Destino de {period}"));
        var end = from.AddMonths(1).AddDays(-1);
        var res = await svc.PostAsync(c, tx, new(end > PeruTime.Today ? PeruTime.Today : end, $"Asiento de destino {period}", DestinationSource, period, lines), CurrentUser.Id(ctx), ct);
        if (!res.Ok) return Problem(409, res.Error!);
        await audit.WriteAsync(c, tx, ctx, "accounting.destinations", "journal_entry", res.Entry!.Id.ToString(), new { period, total }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new DestinationResult(res.Entry.Id, res.Entry.Number, total));
    }
}
