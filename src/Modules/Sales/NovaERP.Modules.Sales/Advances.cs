using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Sales;

/// <summary>
/// Anticipos de clientes. El comprobante de anticipo se emite contra un pedido confirmado, sin mover stock; la factura final del pedido los descuenta todos
/// y los referencia (PrepaidPayment del XML).
/// </summary>
internal static partial class Endpoints
{
    private const string AdvanceAccountKey = "sales.account.advance", AdvanceAccountDefault = "122";

    private static void MapAdvances(RouteGroupBuilder g) =>
        g.MapPost("/orders/{id:guid}/advance", (Guid id, AdvanceRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, INumberSeries numbering, IJournalPosting journal, IAuditWriter audit,
                IElectronicInvoicing einv, IPartnerLookup partners, IOpenItems openItems) =>
            db.RunAsync(ctx, c => Advance(id, r, ctx, c, pars, numbering, journal, audit, einv, partners, openItems))).RequireAuthorization(SalesPermissions.Invoice);

    private static async Task<string> AdvanceAccountAsync(NpgsqlConnection c, IParameters pars, DateOnly date, CancellationToken ct) =>
        (await pars.GetAsync(c, AdvanceAccountKey, date, ct))?.Value ?? AdvanceAccountDefault;

    /// <summary>Un RUC para facturar; documento del adquirente en boletas grandes.</summary>
    private static async Task<string?> CheckBuyerAsync(NpgsqlConnection c, IParameters pars, bool isBoleta, string docType, string? docNumber, decimal total, DateOnly issue, CancellationToken ct)
    {
        if (!isBoleta && (docType != "6" || !PeruDocuments.IsValidRuc(docNumber)))
            return "Una factura requiere un cliente con RUC válido. Para clientes con DNI u otro documento emita una boleta (serie B).";
        if (isBoleta && (docType == "0" || string.IsNullOrWhiteSpace(docNumber)))
        {
            var limit = await pars.GetAsync(c, SalesParameters.BoletaIdThreshold, issue, ct);
            if (limit is null || !decimal.TryParse(limit.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var max))
                return "Falta configurar el monto desde el que la boleta identifica al adquirente. Complete la configuración de ventas.";
            if (total > max) return $"Una boleta mayor a {max.ToString("0.00", CultureInfo.InvariantCulture)} debe identificar al adquirente con su documento.";
        }
        return null;
    }

    private static async Task<IResult> Advance(Guid id, AdvanceRequest r, HttpContext ctx, NpgsqlConnection c, IParameters pars, INumberSeries numbering, IJournalPosting journal,
        IAuditWriter audit, IElectronicInvoicing einv, IPartnerLookup partners, IOpenItems openItems)
    {
        var ct = ctx.RequestAborted;
        if (r.SeriesCode is null || !InvoiceSeries().IsMatch(r.SeriesCode)) return Problem(400, "Serie inválida: F más tres letras o dígitos para facturas (p. ej. F001), B para boletas (p. ej. B001).");
        var isBoleta = r.SeriesCode[0] == 'B';
        var docCode = isBoleta ? Sunat.BoletaCode : Sunat.InvoiceCode;
        var docName = isBoleta ? "Boleta" : "Factura";
        var issue = r.IssueDate ?? Today;
        if (issue > Today) return Problem(400, "La fecha de emisión no puede ser futura.");
        var affectation = r.Affectation ?? TaxAff.Taxed;
        if (affectation is not (TaxAff.Taxed or TaxAff.Exempt or TaxAff.Unaffected)) return Problem(400, "Afectación inválida.");
        if (r.Amount <= 0 || decimal.Round(r.Amount, 2) != r.Amount) return Problem(400, "Importe del anticipo inválido (mayor que cero, 2 decimales).");

        await using var tx = await c.BeginTransactionAsync(ct);
        var h = await Store.HeaderAsync(c, tx, id, true, ct);
        if (h is null) return Results.NotFound();
        if (h.DocType != SalesDocTypes.Order || h.Status != OrderStatuses.Confirmed) return Problem(409, "El anticipo se factura sobre un pedido confirmado y todavía sin factura.");
        if (issue < h.IssueDate) return Problem(400, "El anticipo no puede tener fecha anterior al pedido.");
        var due = r.DueDate ?? issue;
        if (due < issue) return Problem(400, "El vencimiento no puede ser anterior a la emisión.");

        if (h.Currency != ForeignCurrencies.Local) return Problem(409, "Los anticipos en moneda extranjera aún no se soportan.");
        // El importe pedido incluye el IGV; el comprobante declara base e IGV calculado sobre ella.
        var @base = affectation == TaxAff.Taxed ? R2(r.Amount / (1 + h.IgvRate)) : r.Amount;
        var igv = affectation == TaxAff.Taxed ? R2(@base * h.IgvRate) : 0m;
        var total = @base + igv;
        var advances = await Advances.LiveAsync(c, tx, id, ct);
        var ordered = affectation switch { TaxAff.Taxed => h.Totals.Taxable, TaxAff.Exempt => h.Totals.Exempt, _ => h.Totals.Unaffected };
        var already = advances.Where(a => a.Affectation == affectation).Sum(a => a.Base);
        if (already + @base > ordered) return Problem(409, $"Los anticipos superan el valor del pedido con esa afectación (disponible: {(ordered - already).ToString("0.00", CultureInfo.InvariantCulture)} sin IGV).");
        if (advances.Sum(a => a.Total) + total >= h.Totals.Total) return Problem(409, "Los anticipos deben sumar menos que el total del pedido: la factura final lleva el saldo.");

        if (await CheckBuyerAsync(c, pars, isBoleta, h.PartnerDocType, h.PartnerDocNumber, total, issue, ct) is { } buyer) return Problem(409, buyer);
        if (!await einv.IssuerConfiguredAsync(c, ct)) return Problem(409, "Faltan los datos del emisor (RUC y razón social) de facturación electrónica. Configúrelos antes de facturar.");
        var receivable = (await pars.GetAsync(c, SalesParameters.Receivable, issue, ct))?.Value;
        var igvAcc = (await pars.GetAsync(c, SalesParameters.Igv, issue, ct))?.Value;
        if (receivable is null || igvAcc is null) return Problem(409, "Faltan cuentas contables de ventas. Complete la configuración de ventas.");
        var advanceAcc = await AdvanceAccountAsync(c, pars, issue, ct);

        var invoiceId = Guid.NewGuid();
        await numbering.EnsureAsync(c, tx, "sales.invoice", r.SeriesCode, ct);
        var issued = await numbering.NextAsync(c, tx, "sales.invoice", r.SeriesCode, ct);
        var number = issued.Formatted;
        var description = string.IsNullOrWhiteSpace(r.Description) ? $"Anticipo del pedido {h.Number}" : r.Description.Trim();
        if (description.Length > 250) return Problem(400, "La descripción es demasiado larga (máx. 250 caracteres).");

        var jl = new List<JournalLineDraft> { new(receivable, total, 0, $"{docName} {number}"), new(advanceAcc, 0, @base, $"Anticipo {number}") };
        if (igv > 0) jl.Add(new(igvAcc, 0, igv, $"IGV {number}"));
        var je = await journal.PostAsync(c, tx, new(issue, $"{docName} {number} (anticipo) — {h.PartnerName}", "sales.invoice", number, jl,
            JournalDocument.For(h.PartnerDocType, h.PartnerDocNumber, docCode, number, issue, due)), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        decimal taxable = affectation == TaxAff.Taxed ? @base : 0, exempt = affectation == TaxAff.Exempt ? @base : 0, unaffected = affectation == TaxAff.Unaffected ? @base : 0;
        await using (var ins = new NpgsqlCommand("""
            insert into sales.invoices(id, number, order_id, partner_id, partner_name, partner_doc_type, partner_doc_number, issue_date, due_date, taxable, exempt, unaffected, igv, total,
                                       cost_of_sales, journal_entry_id, journal_number, created_by, doc_type_code, is_advance)
            values (@id, @num, @o, @p, @pn, @pdt, @pdn, @d, @due, @tx, @ex, @un, @igv, @tot, 0, @je, @jn, @by, @dtc, true)
            """, c, tx))
        {
            ins.Parameters.AddWithValue("id", invoiceId); ins.Parameters.AddWithValue("num", number); ins.Parameters.AddWithValue("o", id); ins.Parameters.AddWithValue("p", h.PartnerId);
            ins.Parameters.AddWithValue("pn", h.PartnerName); ins.Parameters.AddWithValue("pdt", h.PartnerDocType); ins.Parameters.AddWithValue("pdn", (object?)h.PartnerDocNumber ?? DBNull.Value);
            ins.Parameters.AddWithValue("d", issue); ins.Parameters.AddWithValue("due", due); ins.Parameters.AddWithValue("tx", taxable); ins.Parameters.AddWithValue("ex", exempt);
            ins.Parameters.AddWithValue("un", unaffected); ins.Parameters.AddWithValue("igv", igv); ins.Parameters.AddWithValue("tot", total);
            ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number); ins.Parameters.AddWithValue("dtc", docCode);
            ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await using (var il = new NpgsqlCommand("insert into sales.invoice_lines(invoice_id, line_no, item_code, description, quantity, unit_price, discount_pct, affectation, net_amount, cost_value) values (@i, 1, 'ANTICIPO', @d, 1, @p, 0, @a, @p, 0)", c, tx))
        {
            il.Parameters.AddWithValue("i", invoiceId); il.Parameters.AddWithValue("d", description); il.Parameters.AddWithValue("p", @base); il.Parameters.AddWithValue("a", affectation);
            await il.ExecuteNonQueryAsync(ct);
        }
        var prep = await einv.PrepareAsync(c, tx, invoiceId, new(docCode, r.SeriesCode, issued.Number, issue, TimeOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)), due > issue ? due : null, "PEN", "0101",
            new(h.PartnerDocType, string.IsNullOrWhiteSpace(h.PartnerDocNumber) ? "-" : h.PartnerDocNumber, h.PartnerName), h.IgvRate, taxable, exempt, unaffected, igv, total, due > issue,
            [new EInvoiceLine(1, "ANTICIPO", description, "NIU", 1m, @base, 0m, affectation, @base)]), ct);
        if (!prep.Ok) return Problem(409, $"Facturación electrónica: {prep.Error}");
        await openItems.AddAsync(c, tx, new(invoiceId, OpenItemKinds.Receivable, h.PartnerId, h.PartnerName, docCode, number, issue, due, total, receivable, h.PartnerDocType, h.PartnerDocNumber), ct);
        await audit.WriteAsync(c, tx, ctx, "sales.advance", "sales_invoice", invoiceId.ToString(), new { number, order = h.Number, total, journal = je.Entry.Number }, ct);
        await tx.CommitAsync(ct);
        try { await einv.SendAsync(c, invoiceId, ct); } catch (Exception e) when (e is not OperationCanceledException) { /* el estado del comprobante ya refleja el error */ }
        return Results.Created($"/api/sales/invoices/{invoiceId}", await WithElectronic(c, einv, invoiceId, ct));
    }
}

/// <summary>Consultas de anticipos. «Vigente» = ni anulado ni dejado sin efecto por una nota de crédito.</summary>
internal static class Advances
{
    private const string Dead = "(exists (select 1 from sales.voidings v where v.source_id = i.id) or exists (select 1 from sales.notes n where n.invoice_id = i.id and n.doc_type_code = '07' and not exists (select 1 from sales.voidings w where w.source_id = n.id)))";

    public sealed record Live(Guid Id, string DocTypeCode, string Number, DateOnly IssueDate, string Affectation, decimal Base, decimal Igv, decimal Total);

    public static async Task<List<Live>> LiveAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid orderId, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand($"""
            select i.id, i.doc_type_code, i.number, i.issue_date, l.affectation, l.net_amount, i.igv, i.total
            from sales.invoices i join sales.invoice_lines l on l.invoice_id = i.id and l.line_no = 1
            where i.order_id = @o and i.is_advance and not {Dead} order by i.created_at
            """, c, tx);
        q.Parameters.AddWithValue("o", orderId);
        var list = new List<Live>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateOnly>(3), r.GetString(4), r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7)));
        return list;
    }

    public static async Task<List<AdvanceSummary>> SummariesAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid orderId, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand($"""
            select i.id, i.doc_type_code, i.number, i.issue_date, l.affectation, l.net_amount, i.total,
                   exists (select 1 from sales.advance_applications a where a.advance_invoice_id = i.id and not exists (select 1 from sales.voidings v where v.source_id = a.invoice_id)),
                   {Dead}
            from sales.invoices i join sales.invoice_lines l on l.invoice_id = i.id and l.line_no = 1
            where i.order_id = @o and i.is_advance order by i.created_at
            """, c, tx);
        q.Parameters.AddWithValue("o", orderId);
        var list = new List<AdvanceSummary>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateOnly>(3), r.GetString(4), r.GetDecimal(5), r.GetDecimal(6), r.GetBoolean(7), r.GetBoolean(8)));
        return list;
    }

    /// <summary>¿El anticipo está descontado en una factura final vigente?</summary>
    public static async Task<bool> AppliedAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid advanceId, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("select exists (select 1 from sales.advance_applications a where a.advance_invoice_id = @id and not exists (select 1 from sales.voidings v where v.source_id = a.invoice_id))", c, tx);
        q.Parameters.AddWithValue("id", advanceId);
        return (bool)(await q.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Anticipos que descuenta una factura, como van en su XML.</summary>
    public static async Task<List<PrepaidData>> PrepaidAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid invoiceId, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("select d.doc_type_code, d.number, a.affectation, a.base_amount, a.total, d.issue_date from sales.advance_applications a join sales.invoices d on d.id = a.advance_invoice_id where a.invoice_id = @id order by d.number", c, tx);
        q.Parameters.AddWithValue("id", invoiceId);
        var list = new List<PrepaidData>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new(r.GetString(0) == Sunat.BoletaCode ? "03" : "02", r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4), r.GetFieldValue<DateOnly>(5)));
        return list;
    }
}
