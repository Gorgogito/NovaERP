using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Purchasing;

/// <summary>Anticipos a proveedores: se registra su comprobante contra la orden confirmada y las facturas siguientes lo descuentan.</summary>
internal static partial class Endpoints
{
    private const string AdvanceAccountKey = "purchasing.account.advance", AdvanceAccountDefault = "422";

    private static void MapAdvances(RouteGroupBuilder g) =>
        g.MapPost("/orders/{id:guid}/advances", (Guid id, PurchaseAdvanceRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, IJournalPosting journal, IPartnerLookup partners, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => Advance(id, r, ctx, c, pars, journal, partners, openItems, audit))).RequireAuthorization(PurchasingPermissions.Bill);

    private static async Task<string> AdvanceAccountAsync(NpgsqlConnection c, IParameters pars, DateOnly date, CancellationToken ct) =>
        (await pars.GetAsync(c, AdvanceAccountKey, date, ct))?.Value ?? AdvanceAccountDefault;

    private static async Task<IResult> Advance(Guid orderId, PurchaseAdvanceRequest r, HttpContext ctx, NpgsqlConnection c, IParameters pars, IJournalPosting journal,
        IPartnerLookup partners, IOpenItems openItems, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var series = r.Series?.Trim().ToUpperInvariant() ?? "";
        var docNumber = r.Number?.Trim() ?? "";
        if (!SupplierSeries().IsMatch(series)) return Problem(400, "Serie del comprobante inválida (hasta 4 letras o dígitos).");
        if (!SupplierNumber().IsMatch(docNumber) || long.Parse(docNumber) == 0) return Problem(400, "Número del comprobante inválido (hasta 8 dígitos).");
        if (r.IssueDate.Year < 2000 || r.IssueDate > PeruTime.Today) return Problem(400, "La fecha de emisión no puede ser futura.");
        var posting = r.PostingDate ?? PeruTime.Today;
        if (posting < r.IssueDate || posting > PeruTime.Today) return Problem(400, "La fecha de registro debe estar entre la emisión y hoy.");
        var affectation = r.Affectation ?? "taxed";
        if (affectation is not ("taxed" or "exempt" or "unaffected")) return Problem(400, "Afectación inválida.");
        if (r.Amount <= 0 || decimal.Round(r.Amount, 2) != r.Amount) return Problem(400, "Importe del anticipo inválido (mayor que cero, 2 decimales).");

        await using var tx = await c.BeginTransactionAsync(ct);
        var h = await Store.OrderAsync(c, tx, orderId, true, ct);
        if (h is null) return Results.NotFound();
        if (h.Status != PurchaseStatuses.Confirmed) return Problem(409, "El anticipo se registra sobre una orden confirmada (y aprobada, si lo requería).");
        if (h.PartnerDocType != "6") return Problem(409, "Una factura requiere un proveedor con RUC.");
        if (h.Currency != ForeignCurrencies.Local) return Problem(409, "Los anticipos en moneda extranjera aún no se soportan.");
        if (await IgvRateAsync(c, pars, r.IssueDate, ct) is not { } rate) return Problem(409, "Falta configurar la tasa del IGV.");

        // El importe incluye el IGV; el IGV puede indicarse como figura en el comprobante.
        var @base = affectation == "taxed" ? PurchaseAmounts.R2(r.Amount / (1 + rate)) : r.Amount;
        var igv = r.Amount - @base;
        if (r.Igv is { } stated)
        {
            if (stated < 0 || decimal.Round(stated, 2) != stated || Math.Abs(stated - igv) > 1.00m || (affectation != "taxed" && stated != 0))
                return Problem(400, $"El IGV indicado no corresponde: según el importe es {igv:0.00}.");
            igv = stated; @base = r.Amount - igv;
        }
        var previous = (await Advances.ListAsync(c, tx, orderId, ct)).Sum(a => a.Total);
        if (previous + r.Amount >= h.Total) return Problem(409, "Los anticipos deben sumar menos que el total de la orden: la factura final lleva el saldo.");

        var igvAcc = (await pars.GetAsync(c, PurchasingParameters.Igv, posting, ct))?.Value;
        var payable = (await pars.GetAsync(c, PurchasingParameters.Payable, posting, ct))?.Value;
        if (igvAcc is null || payable is null) return Problem(409, "Faltan cuentas contables de compras. Complete la configuración de compras.");
        var advanceAcc = await AdvanceAccountAsync(c, pars, posting, ct);
        var partner = await partners.GetAsync(c, h.PartnerId, ct);
        var due = r.DueDate ?? r.IssueDate.AddDays(partner?.PaymentTermsDays ?? 0);
        if (due < r.IssueDate) return Problem(400, "El vencimiento no puede ser anterior a la emisión.");
        var number = $"{series}-{long.Parse(docNumber)}";
        await using (var dup = new NpgsqlCommand("select 1 from purchasing.invoices where partner_id = @p and doc_type_code = @t and series = @s and doc_number = @n and reversed_at is null", c, tx))
        {
            dup.Parameters.AddWithValue("p", h.PartnerId); dup.Parameters.AddWithValue("t", SupplierDocTypes.Invoice); dup.Parameters.AddWithValue("s", series); dup.Parameters.AddWithValue("n", long.Parse(docNumber));
            if (await dup.ExecuteScalarAsync(ct) is not null) return Problem(409, $"El comprobante {number} de este proveedor ya está registrado.");
        }

        decimal detraction = 0;
        if (!string.IsNullOrWhiteSpace(r.DetractionCode))
        {
            var spot = await Detractions.ComputeAsync(pars, c, r.DetractionCode, r.Amount, r.IssueDate, ct);
            if (spot.Error is not null) return Problem(409, spot.Error);
            detraction = spot.Amount;
        }

        var jl = new List<JournalLineDraft> { new(advanceAcc, @base, 0, $"Anticipo {number} — orden {h.Number}") };
        if (igv > 0) jl.Add(new(igvAcc, igv, 0, $"IGV {number}"));
        jl.Add(new(payable, 0, r.Amount, $"Por pagar {number} — {h.PartnerName}"));
        var je = await journal.PostAsync(c, tx, new(posting, $"Anticipo {number} — {h.PartnerName}", "purchasing.invoice", number, jl,
            JournalDocument.For(h.PartnerDocType, h.PartnerDocNumber, SupplierDocTypes.Invoice, number, r.IssueDate, due)), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        var id = Guid.NewGuid();
        await using (var ins = new NpgsqlCommand("""
            insert into purchasing.invoices(id, order_id, partner_id, partner_name, partner_doc_number, doc_type_code, series, doc_number, issue_date, due_date, posting_date,
                                            taxable, exempt, unaffected, igv, total, journal_entry_id, journal_number, created_by, detraction_code, detraction_amount, is_advance)
            values (@id, @o, @p, @pn, @pdn, @t, @s, @num, @d, @due, @post, @tx, @ex, @un, @igv, @tot, @je, @jn, @by, @dc, @da, true)
            """, c, tx))
        {
            ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("o", orderId); ins.Parameters.AddWithValue("p", h.PartnerId); ins.Parameters.AddWithValue("pn", h.PartnerName);
            ins.Parameters.AddWithValue("pdn", (object?)h.PartnerDocNumber ?? DBNull.Value); ins.Parameters.AddWithValue("t", SupplierDocTypes.Invoice); ins.Parameters.AddWithValue("s", series);
            ins.Parameters.AddWithValue("num", long.Parse(docNumber)); ins.Parameters.AddWithValue("d", r.IssueDate); ins.Parameters.AddWithValue("due", due); ins.Parameters.AddWithValue("post", posting);
            ins.Parameters.AddWithValue("tx", affectation == "taxed" ? @base : 0m); ins.Parameters.AddWithValue("ex", affectation == "exempt" ? @base : 0m);
            ins.Parameters.AddWithValue("un", affectation == "unaffected" ? @base : 0m); ins.Parameters.AddWithValue("igv", igv); ins.Parameters.AddWithValue("tot", r.Amount);
            ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number);
            ins.Parameters.AddWithValue("dc", detraction > 0 ? r.DetractionCode! : DBNull.Value); ins.Parameters.AddWithValue("da", detraction);
            ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await openItems.AddAsync(c, tx, new(id, OpenItemKinds.Payable, h.PartnerId, h.PartnerName, SupplierDocTypes.Invoice, number, r.IssueDate, due, r.Amount, payable, h.PartnerDocType, h.PartnerDocNumber, DetractionAmount: detraction), ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.advance", "purchase_invoice", id.ToString(), new { number, order = h.Number, total = r.Amount, journal = je.Entry.Number }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/purchasing/invoices/{id}", await Store.InvoiceDtoAsync(c, id, ct));
    }
}

internal static class Advances
{
    public sealed record Row(Guid Id, string Number, DateOnly IssueDate, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, bool Applied);

    /// <summary>Anticipos vigentes de una orden; Applied = descontado en una factura vigente.</summary>
    public static async Task<List<Row>> ListAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid orderId, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("""
            select i.id, i.series || '-' || i.doc_number, i.issue_date, i.taxable, i.exempt, i.unaffected, i.igv, i.total,
                   exists (select 1 from purchasing.advance_applications a join purchasing.invoices f on f.id = a.invoice_id where a.advance_invoice_id = i.id and f.reversed_at is null)
            from purchasing.invoices i where i.order_id = @o and i.is_advance and i.reversed_at is null order by i.created_at
            """, c, tx);
        q.Parameters.AddWithValue("o", orderId);
        var list = new List<Row>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new(r.GetGuid(0), r.GetString(1), r.GetFieldValue<DateOnly>(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7), r.GetBoolean(8)));
        return list;
    }
}
