using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Treasury;

/// <summary>
/// Saldos a favor de clientes al cierre (decisión B7, docs/contabilidad/decisiones-contables-2026-12-11.md): un saldo acreedor en cuentas por cobrar
/// se presenta como pasivo (Dr cuenta por cobrar / Cr 4699) con extorno al día siguiente, como la diferencia de cambio.
/// </summary>
internal static partial class Endpoints
{
    private static void MapReclassification(RouteGroupBuilder g) =>
        g.MapPost("/customer-credit-reclassification", (ReclassificationRequest r, HttpContext ctx, ITenantDatabase db, IJournalPosting journal, IAccountingBooks books, IParameters pars, IAuditWriter audit) =>
            db.RunAsync(ctx, c => Reclassify(r, ctx, c, journal, books, pars, audit))).RequireAuthorization(TreasuryPermissions.Reconcile);

    private static async Task<IResult> Reclassify(ReclassificationRequest r, HttpContext ctx, NpgsqlConnection c, IJournalPosting journal, IAccountingBooks books, IParameters pars, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var date = r.Date;
        if (date >= PeruTime.Today || date.Year < 2000) return Problem(400, "La reclasificación es de una fecha de cierre ya pasada (el extorno va al día siguiente).");
        var target = (await pars.GetAsync(c, CustomerCreditAccounts.Parameter, date, ct))?.Value ?? CustomerCreditAccounts.Default;
        if (await books.IsPostingAsync(c, target, ct) != true) return Problem(409, $"La cuenta {target} para saldos a favor de clientes no existe o no admite asientos: créela o indique otra en el parámetro {CustomerCreditAccounts.Parameter}.");

        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var lk = new NpgsqlCommand("select pg_advisory_xact_lock(hashtext('treasury.reclassification'))", c, tx)) await lk.ExecuteNonQueryAsync(ct);
        await using (var q = new NpgsqlCommand("select exists(select 1 from treasury.reclassifications where date = @d)", c, tx))
        {
            q.Parameters.AddWithValue("d", date);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "Esa fecha ya tiene su reclasificación de saldos a favor.");
        }

        // Saldo de cada documento por cobrar a la fecha, en soles de origen; solo los acreedores.
        var lines = new List<JournalLineDraft>();
        decimal total = 0; var documents = 0;
        await using (var q = new NpgsqlCommand("""
            select o.account_code, o.number, o.party_doc_type, o.party_doc_number, o.doc_type, o.issue_date, o.due_date,
                   round(o.amount * o.exchange_rate, 2) + coalesce(a.local, 0) - coalesce(p.local, 0)
            from treasury.open_items o
            left join lateral (select sum(round(x.amount * o.exchange_rate, 2)) local from treasury.adjustments x
                               where x.open_item_id = o.id and x.cancelled_at is null and x.date <= @d) a on true
            left join lateral (select sum(coalesce(x.local_amount, x.amount)) local from treasury.applications x join treasury.payments h on h.id = x.payment_id
                               where x.open_item_id = o.id and h.reversed_at is null and h.date <= @d) p on true
            where o.cancelled_at is null and o.kind = 'receivable' and o.issue_date <= @d order by o.number
            """, c, tx))
        {
            q.Parameters.AddWithValue("d", date);
            await using var rd = await q.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
            {
                var balance = rd.GetDecimal(7);
                if (balance >= 0) continue;
                var document = JournalDocument.For(rd.IsDBNull(2) ? null : rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetString(3), rd.GetString(4), rd.GetString(1),
                    rd.GetFieldValue<DateOnly>(5), rd.GetFieldValue<DateOnly>(6));
                var text = $"Saldo a favor del cliente {rd.GetString(1)}";
                lines.Add(new(rd.GetString(0), -balance, 0, text, Document: document));
                lines.Add(new(target, 0, -balance, text, Document: document));
                total += -balance; documents++;
            }
        }
        if (lines.Count == 0) return Problem(409, "No hay saldos a favor de clientes a esa fecha.");

        var key = date.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var je = await journal.PostAsync(c, tx, new(date, $"Saldos a favor de clientes al {date:dd/MM/yyyy}", "treasury.reclassification", key, lines), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        var back = await journal.ReverseAsync(c, tx, je.Entry!.Id, date.AddDays(1), $"Extorno de saldos a favor de clientes al {date:dd/MM/yyyy}", CurrentUser.Id(ctx), ct);
        if (!back.Ok) return Problem(409, $"Contabilidad: {back.Error}");
        await using (var ins = new NpgsqlCommand("insert into treasury.reclassifications(id, date, journal_number, reversal_number, total, created_by) values (@id, @d, @j, @r, @t, @by)", c, tx))
        {
            ins.Parameters.AddWithValue("id", Guid.NewGuid()); ins.Parameters.AddWithValue("d", date); ins.Parameters.AddWithValue("j", je.Entry.Number);
            ins.Parameters.AddWithValue("r", back.Entry!.Number); ins.Parameters.AddWithValue("t", total); ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await audit.WriteAsync(c, tx, ctx, "treasury.reclassification", "treasury_reclassification", key, new { date, journal = je.Entry.Number, total, documents }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new ReclassificationResult(date, je.Entry.Number, back.Entry!.Number, total, documents));
    }
}
