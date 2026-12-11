using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Treasury;

internal static partial class Endpoints
{
    private static void MapTaxPayments(RouteGroupBuilder g)
    {
        g.MapPost("/tax-payments", (TaxPaymentRequest r, HttpContext ctx, ITenantDatabase db, INumberSeries numbering, IJournalPosting journal, IAuditWriter audit) =>
            db.RunAsync(ctx, c => TaxPaymentAsync(r, ctx, c, numbering, journal, audit))).RequireAuthorization(TreasuryPermissions.Pay);
        g.MapPost("/transfers", (TransferRequest r, HttpContext ctx, ITenantDatabase db, INumberSeries numbering, IJournalPosting journal, IAuditWriter audit) =>
            db.RunAsync(ctx, c => TransferAsync(r, ctx, c, numbering, journal, audit))).RequireAuthorization(TreasuryPermissions.Pay);
    }

    private static async Task<(string Ledger, string Name)?> PenAccountAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("select ledger_code, name from treasury.accounts where id = @id and is_active and currency_code = 'PEN'", c, tx);
        q.Parameters.AddWithValue("id", id);
        await using var rd = await q.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? (rd.GetString(0), rd.GetString(1)) : null;
    }

    private static async Task InsertMovementAsync(NpgsqlConnection c, NpgsqlTransaction tx, HttpContext ctx, Guid id, string number, string kind, string flow, DateOnly date, string partner,
        Guid accountId, string? reference, decimal amount, JournalEntryRef je, CancellationToken ct)
    {
        await using var ins = new NpgsqlCommand("""
            insert into treasury.payments(id, number, kind, flow, date, partner_id, partner_name, account_id, method, reference, amount, journal_entry_id, journal_number, created_by)
            values (@id, @n, @k, @f, @d, @p, @pn, @a, 'other', @ref, @am, @je, @jn, @by)
            """, c, tx);
        ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("n", number); ins.Parameters.AddWithValue("k", kind); ins.Parameters.AddWithValue("f", flow);
        ins.Parameters.AddWithValue("d", date); ins.Parameters.AddWithValue("p", Guid.Empty); ins.Parameters.AddWithValue("pn", partner); ins.Parameters.AddWithValue("a", accountId);
        ins.Parameters.AddWithValue("ref", (object?)reference ?? DBNull.Value); ins.Parameters.AddWithValue("am", amount);
        ins.Parameters.AddWithValue("je", je.Id); ins.Parameters.AddWithValue("jn", je.Number); ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
        await ins.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Pago de un tributo por pagar con cargo a una caja o banco; con la cuenta de detracciones paga con esos fondos (Dr 40… / Cr 1042).</summary>
    private static async Task<IResult> TaxPaymentAsync(TaxPaymentRequest r, HttpContext ctx, NpgsqlConnection c, INumberSeries numbering, IJournalPosting journal, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var tax = r.TaxAccount?.Trim() ?? "";
        if (!(tax.Length >= 4 && tax.StartsWith("40") && tax.All(char.IsAsciiDigit))) return Problem(400, "Indique la cuenta del tributo por pagar (del grupo 40, p. ej. 40111).");
        if (r.Amount <= 0 || decimal.Round(r.Amount, 2) != r.Amount) return Problem(400, "El importe debe ser mayor que cero y tener hasta 2 decimales.");
        var date = r.Date ?? PeruTime.Today;
        if (date > PeruTime.Today || date.Year < 2000) return Problem(400, "La fecha no puede ser futura.");
        var reference = r.Reference?.Trim();
        if (reference is { Length: > 100 }) return Problem(400, "La referencia admite hasta 100 caracteres.");

        await using var tx = await c.BeginTransactionAsync(ct);
        if (await PenAccountAsync(c, tx, r.AccountId, ct) is not var (ledger, _)) return Problem(400, "La cuenta de caja o banco no existe, está inactiva o no es en soles.");
        await numbering.EnsureAsync(c, tx, "treasury.payment", "PG", ct);
        var number = (await numbering.NextAsync(c, tx, "treasury.payment", "PG", ct)).Formatted;
        var text = $"Pago de tributo {tax}" + (reference is null ? "" : $" — {reference}");
        var je = await journal.PostAsync(c, tx, new(date, $"Pago {number} — {text}", "treasury.payment", number,
            [new(tax, r.Amount, 0, text), new(ledger, 0, r.Amount, $"Pago {number}")]), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        var id = Guid.NewGuid();
        await InsertMovementAsync(c, tx, ctx, id, number, "payable", "out", date, "SUNAT — pago de tributos", r.AccountId, reference, r.Amount, new(je.Entry!.Id, je.Entry.Number), ct);
        await audit.WriteAsync(c, tx, ctx, "treasury.tax_payment", "treasury_payment", id.ToString(), new { number, tax, r.Amount }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/treasury/payments/{id}", await PaymentAsync(c, id, ct));
    }

    /// <summary>Traspaso entre dos cajas o bancos en soles (p. ej. liberar fondos de detracciones a la cuenta operativa): Dr destino / Cr origen. Son dos movimientos con un solo asiento.</summary>
    private static async Task<IResult> TransferAsync(TransferRequest r, HttpContext ctx, NpgsqlConnection c, INumberSeries numbering, IJournalPosting journal, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        if (r.FromAccountId == r.ToAccountId) return Problem(400, "Elija dos cuentas distintas.");
        if (r.Amount <= 0 || decimal.Round(r.Amount, 2) != r.Amount) return Problem(400, "El importe debe ser mayor que cero y tener hasta 2 decimales.");
        var date = r.Date ?? PeruTime.Today;
        if (date > PeruTime.Today || date.Year < 2000) return Problem(400, "La fecha no puede ser futura.");
        var reference = r.Reference?.Trim();
        if (reference is { Length: > 100 }) return Problem(400, "La referencia admite hasta 100 caracteres.");

        await using var tx = await c.BeginTransactionAsync(ct);
        if (await PenAccountAsync(c, tx, r.FromAccountId, ct) is not var (fromLedger, fromName)) return Problem(400, "La cuenta de origen no existe, está inactiva o no es en soles.");
        if (await PenAccountAsync(c, tx, r.ToAccountId, ct) is not var (toLedger, toName)) return Problem(400, "La cuenta de destino no existe, está inactiva o no es en soles.");
        if (fromLedger == toLedger) return Problem(409, $"«{fromName}» y «{toName}» usan la misma cuenta contable ({fromLedger}): el traspaso no tendría efecto contable.");
        await numbering.EnsureAsync(c, tx, "treasury.payment", "PG", ct);
        var outNumber = (await numbering.NextAsync(c, tx, "treasury.payment", "PG", ct)).Formatted;
        await numbering.EnsureAsync(c, tx, "treasury.collection", "CB", ct);
        var inNumber = (await numbering.NextAsync(c, tx, "treasury.collection", "CB", ct)).Formatted;
        var text = $"Traspaso de {fromName} a {toName}" + (reference is null ? "" : $" — {reference}");
        var je = await journal.PostAsync(c, tx, new(date, $"Traspaso {outNumber}/{inNumber} — {text}", "treasury.payment", outNumber,
            [new(toLedger, r.Amount, 0, text), new(fromLedger, 0, r.Amount, text)]), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        var outId = Guid.NewGuid();
        var entry = new JournalEntryRef(je.Entry!.Id, je.Entry.Number);
        await InsertMovementAsync(c, tx, ctx, outId, outNumber, "payable", "out", date, $"Traspaso a {toName}", r.FromAccountId, reference, r.Amount, entry, ct);
        await InsertMovementAsync(c, tx, ctx, Guid.NewGuid(), inNumber, "receivable", "in", date, $"Traspaso desde {fromName}", r.ToAccountId, reference, r.Amount, entry, ct);
        await audit.WriteAsync(c, tx, ctx, "treasury.transfer", "treasury_payment", outId.ToString(), new { outNumber, inNumber, r.Amount }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/treasury/payments/{outId}", await PaymentAsync(c, outId, ct));
    }

    private readonly record struct JournalEntryRef(Guid Id, string Number);
}
