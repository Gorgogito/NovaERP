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
/// Diferencia de cambio al cierre: los saldos en moneda extranjera se ajustan al tipo de la fecha (activos a compra, pasivos a venta) y el ajuste se extorna
/// al día siguiente, de modo que cobros y pagos sigan midiendo la diferencia contra el valor de origen.
/// </summary>
internal static partial class Endpoints
{
    private static void MapRevaluation(RouteGroupBuilder g) =>
        g.MapPost("/revaluation", (RevaluationRequest r, HttpContext ctx, ITenantDatabase db, IJournalPosting journal, IAccountingBooks books, IExchangeRates rates, IAuditWriter audit) =>
            db.RunAsync(ctx, c => Revalue(r, ctx, c, journal, books, rates, audit))).RequireAuthorization(TreasuryPermissions.Reconcile);

    private static async Task<IResult> Revalue(RevaluationRequest r, HttpContext ctx, NpgsqlConnection c, IJournalPosting journal, IAccountingBooks books, IExchangeRates rates, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var date = r.Date;
        if (date >= PeruTime.Today || date.Year < 2000) return Problem(400, "La revaluación es de una fecha de cierre ya pasada (el extorno va al día siguiente).");

        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var lk = new NpgsqlCommand("select pg_advisory_xact_lock(hashtext('treasury.revaluation'))", c, tx)) await lk.ExecuteNonQueryAsync(ct);
        await using (var q = new NpgsqlCommand("select exists(select 1 from treasury.revaluations where date = @d)", c, tx))
        {
            q.Parameters.AddWithValue("d", date);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "Esa fecha ya tiene su ajuste por diferencia de cambio.");
        }

        // Saldo de cada documento a la fecha, en su moneda y en soles de origen.
        var items = new List<(string Kind, string Account, string Currency, string Number, decimal Balance, decimal Local, JournalDocument Document)>();
        await using (var q = new NpgsqlCommand("""
            select o.kind, o.account_code, o.currency_code, o.number,
                   o.amount + coalesce(a.total, 0) - coalesce(p.total, 0),
                   round(o.amount * o.exchange_rate, 2) + coalesce(a.local, 0) - coalesce(p.local, 0),
                   o.party_doc_type, o.party_doc_number, o.doc_type, o.issue_date, o.due_date
            from treasury.open_items o
            left join lateral (select sum(x.amount) total, sum(round(x.amount * o.exchange_rate, 2)) local from treasury.adjustments x
                               where x.open_item_id = o.id and x.cancelled_at is null and x.date <= @d) a on true
            left join lateral (select sum(x.amount) total, sum(coalesce(x.local_amount, x.amount)) local from treasury.applications x join treasury.payments h on h.id = x.payment_id
                               where x.open_item_id = o.id and h.reversed_at is null and h.date <= @d) p on true
            where o.cancelled_at is null and o.currency_code <> 'PEN' and o.issue_date <= @d order by o.number
            """, c, tx))
        {
            q.Parameters.AddWithValue("d", date);
            await using var rd = await q.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
                items.Add((rd.GetString(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), rd.GetDecimal(4), rd.GetDecimal(5),
                    JournalDocument.For(rd.IsDBNull(6) ? null : rd.GetString(6), rd.IsDBNull(7) ? null : rd.GetString(7), rd.GetString(8), rd.GetString(3),
                        rd.GetFieldValue<DateOnly>(9), rd.GetFieldValue<DateOnly>(10))));
        }
        var banks = new List<(string Ledger, string Name, string Currency, decimal Balance, decimal Local)>();
        await using (var q = new NpgsqlCommand("""
            select a.ledger_code, a.name, a.currency_code,
                   coalesce(sum(case when p.flow = 'in' then p.amount else -p.amount end), 0),
                   coalesce(sum(case when p.flow = 'in' then round(p.amount * p.exchange_rate, 2) else -round(p.amount * p.exchange_rate, 2) end), 0)
            from treasury.accounts a left join treasury.payments p on p.account_id = a.id and p.reversed_at is null and p.date <= @d
            where a.currency_code <> 'PEN' group by a.id, a.ledger_code, a.name, a.currency_code order by a.code
            """, c, tx))
        {
            q.Parameters.AddWithValue("d", date);
            await using var rd = await q.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct)) banks.Add((rd.GetString(0), rd.GetString(1), rd.GetString(2), rd.GetDecimal(3), rd.GetDecimal(4)));
        }

        var closing = new Dictionary<string, ExchangeRateDto>();
        foreach (var currency in items.Select(i => i.Currency).Concat(banks.Select(b => b.Currency)).Distinct())
        {
            if (await rates.OnAsync(c, currency, date, ct) is not { } rate) return Problem(409, $"Registre el tipo de cambio de {currency} al {date:dd/MM/yyyy} (o anterior).");
            closing[currency] = rate;
        }

        var gainAcc = await books.ExchangeAccountAsync(c, true, ct);
        var lossAcc = await books.ExchangeAccountAsync(c, false, ct);
        var lines = new List<JournalLineDraft>();
        decimal gain = 0, loss = 0;
        // asset: un aumento del saldo en soles es ganancia; en un pasivo, pérdida.
        void Adjust(string account, bool asset, decimal difference, string text, JournalDocument? document)
        {
            if (difference == 0) return;
            var debit = asset ? difference > 0 : difference < 0;
            var amount = Math.Abs(difference);
            lines.Add(new(account, debit ? amount : 0, debit ? 0 : amount, text, Document: document));
            if (debit) { gain += amount; lines.Add(new(gainAcc, 0, amount, text, Document: document)); }
            else { loss += amount; lines.Add(new(lossAcc, amount, 0, text, Document: document)); }
        }
        foreach (var i in items.Where(i => i.Balance != 0 || i.Local != 0))
        {
            var asset = i.Kind == OpenItemKinds.Receivable;
            var rate = asset ? closing[i.Currency].Buy : closing[i.Currency].Sell;
            Adjust(i.Account, asset, ForeignCurrencies.ToLocal(i.Balance, rate) - i.Local, $"Diferencia de cambio {i.Number}", i.Document);
        }
        foreach (var b in banks)
            Adjust(b.Ledger, true, ForeignCurrencies.ToLocal(b.Balance, closing[b.Currency].Buy) - b.Local, $"Diferencia de cambio {b.Name}", null);
        if (lines.Count == 0) return Problem(409, "No hay diferencias de cambio que registrar a esa fecha.");

        var key = date.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var je = await journal.PostAsync(c, tx, new(date, $"Diferencia de cambio al {date:dd/MM/yyyy}", "treasury.revaluation", key, lines), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        var back = await journal.ReverseAsync(c, tx, je.Entry!.Id, date.AddDays(1), $"Extorno de la diferencia de cambio al {date:dd/MM/yyyy}", CurrentUser.Id(ctx), ct);
        if (!back.Ok) return Problem(409, $"Contabilidad: {back.Error}");

        await using (var ins = new NpgsqlCommand("insert into treasury.revaluations(id, date, journal_number, reversal_number, gain, loss, created_by) values (@id, @d, @j, @r, @g, @l, @by)", c, tx))
        {
            ins.Parameters.AddWithValue("id", Guid.NewGuid()); ins.Parameters.AddWithValue("d", date); ins.Parameters.AddWithValue("j", je.Entry.Number);
            ins.Parameters.AddWithValue("r", back.Entry!.Number); ins.Parameters.AddWithValue("g", gain); ins.Parameters.AddWithValue("l", loss);
            ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await audit.WriteAsync(c, tx, ctx, "treasury.revaluation", "treasury_revaluation", key, new { date, journal = je.Entry.Number, gain, loss }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new RevaluationResult(date, je.Entry.Number, back.Entry!.Number, gain, loss));
    }
}
