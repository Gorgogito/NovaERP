using System.Text.Json;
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
/// «Reemitir» un comprobante o nota rechazado cuando la operación sí ocurrió (docs/contabilidad/criterios-contables.md, A1.4):
/// contra-asiento del original, el mismo asiento con el número nuevo, y el comprobante nuevo hereda el movimiento de stock,
/// su costo, el saldo y los cobros. El kardex no se toca. Cantidades e importes no cambian: para eso hay que revertir.
/// </summary>
internal static partial class Endpoints
{
    /// <summary>Días calendario tras la emisión en los que el reemplazo conserva la fecha original (RS 48-2026).</summary>
    private const int ReissueDateWindowDays = 3;

    private static void MapReissue(RouteGroupBuilder g)
    {
        g.MapPost("/invoices/{id:guid}/reissue", (Guid id, ReissueRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, INumberSeries numbering, IJournalPosting journal,
                IAuditWriter audit, IElectronicInvoicing einv, IPartnerLookup partners, IOpenItems openItems) =>
            db.RunAsync(ctx, c => ReissueInvoice(id, r, ctx, c, pars, numbering, journal, audit, einv, partners, openItems)))
            .RequireAuthorization(SalesPermissions.Void).RequireAuthorization(SalesPermissions.Invoice);

        g.MapPost("/notes/{id:guid}/reissue", (Guid id, ReissueRequest r, HttpContext ctx, ITenantDatabase db, INumberSeries numbering, IJournalPosting journal,
                IAuditWriter audit, IElectronicInvoicing einv, IOpenItems openItems) =>
            db.RunAsync(ctx, c => ReissueNote(id, r, ctx, c, numbering, journal, audit, einv, openItems)))
            .RequireAuthorization(SalesPermissions.Void).RequireAuthorization(SalesPermissions.Invoice);
    }

    private sealed record Rejection(string Number, string Series, DateOnly IssueDate, DateOnly OperationDate, Guid JournalEntryId, string Reason);
    private sealed record Reposted(PostedEntry Entry, PostedEntry Contra);

    /// <summary>Bloquea el comprobante de origen y comprueba que el documento esté rechazado y sin regularizar.</summary>
    private static async Task<(Rejection? Doc, IResult? Error)> LoadRejectedAsync(bool isNote, Guid id, NpgsqlConnection c, NpgsqlTransaction tx, IElectronicInvoicing einv, CancellationToken ct)
    {
        var sql = isNote
            ? "select n.number, n.issue_date, coalesce(n.operation_date, n.issue_date), n.journal_entry_id from sales.notes n join sales.invoices i on i.id = n.invoice_id where n.id = @id for update of i"
            : "select number, issue_date, coalesce(operation_date, issue_date), journal_entry_id from sales.invoices where id = @id for update";
        string number; DateOnly issue, operation; Guid entry;
        await using (var q = new NpgsqlCommand(sql, c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return (null, Results.NotFound());
            number = r.GetString(0); issue = r.GetFieldValue<DateOnly>(1); operation = r.GetFieldValue<DateOnly>(2); entry = r.GetGuid(3);
        }
        var electronic = await einv.GetAsync(c, id, ct);
        if (electronic?.Status != EDocStatuses.Rejected) return (null, Problem(409, "Solo se reemite un comprobante rechazado por SUNAT/OSE."));
        await using (var q = new NpgsqlCommand("select exists(select 1 from sales.voidings where source_id = @id)", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return (null, Problem(409, "El comprobante ya fue revertido o reemplazado."));
        }
        return (new(number, number[..number.LastIndexOf('-')], issue, operation, entry, $"Rechazado {electronic.ResponseCode}: {electronic.ResponseDescription}"), null);
    }

    private static (DateOnly Date, string? Error) ReissueDate(DateOnly? requested, DateOnly original)
    {
        var date = requested ?? (Today.DayNumber - original.DayNumber <= ReissueDateWindowDays ? original : Today);
        if (date > Today) return (date, "La fecha de emisión no puede ser futura.");
        if (date < original) return (date, "La fecha de emisión no puede ser anterior a la del comprobante rechazado.");
        return (date, null);
    }

    /// <summary>Contra-asiento y asiento nuevo, en la fecha de la operación si su periodo sigue abierto; si no, hoy.</summary>
    private static async Task<(Reposted? Result, string? Error)> RepostAsync(NpgsqlConnection c, NpgsqlTransaction tx, IJournalPosting journal,
        Rejection old, string number, string description, JournalDocument document, Guid? userId, CancellationToken ct)
    {
        var date = old.OperationDate;
        var text = $"Reversión por rechazo de {old.Number}, reemplazado por {number}";
        var contra = await journal.ReverseAsync(c, tx, old.JournalEntryId, date, text, userId, ct);
        if (!contra.Ok && date != Today) contra = await journal.ReverseAsync(c, tx, old.JournalEntryId, date = Today, text, userId, ct);
        if (!contra.Ok) return (null, contra.Error);
        var posted = await journal.RepeatAsync(c, tx, old.JournalEntryId, new(date, description, number, old.Number, document), userId, ct);
        return posted.Ok ? (new(posted.Entry!, contra.Entry!), null) : (null, posted.Error);
    }

    private static async Task MarkReplacedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid oldId, string reason, PostedEntry contra, Guid? userId, CancellationToken ct)
    {
        // Sin movimiento de inventario: la mercadería sigue entregada y ahora la sustenta el comprobante nuevo.
        await using var ins = new NpgsqlCommand("insert into sales.voidings(source_id, reason, journal_entry_id, journal_number, created_by) values (@s, @r, @je, @jn, @by)", c, tx);
        ins.Parameters.AddWithValue("s", oldId); ins.Parameters.AddWithValue("r", reason); ins.Parameters.AddWithValue("je", contra.Id); ins.Parameters.AddWithValue("jn", contra.Number);
        ins.Parameters.AddWithValue("by", (object?)userId ?? DBNull.Value);
        await ins.ExecuteNonQueryAsync(ct);
    }

    private static async Task<IResult> ReissueInvoice(Guid id, ReissueRequest r, HttpContext ctx, NpgsqlConnection c, IParameters pars, INumberSeries numbering, IJournalPosting journal,
        IAuditWriter audit, IElectronicInvoicing einv, IPartnerLookup partners, IOpenItems openItems)
    {
        var ct = ctx.RequestAborted;
        await using var tx = await c.BeginTransactionAsync(ct);
        var (old, error) = await LoadRejectedAsync(false, id, c, tx, einv, ct);
        if (old is null) return error!;

        var seriesCode = r.SeriesCode ?? old.Series;
        if (!InvoiceSeries().IsMatch(seriesCode)) return Problem(400, "Serie inválida: F más tres letras o dígitos para facturas, B para boletas.");
        var isBoleta = seriesCode[0] == 'B';
        var docCode = isBoleta ? Sunat.BoletaCode : Sunat.InvoiceCode;
        var docName = isBoleta ? "Boleta" : "Factura";
        var (issue, dateError) = ReissueDate(r.IssueDate, old.IssueDate);
        if (dateError is not null) return Problem(400, dateError);

        Guid orderId, partnerId; DetractionData? detraction; PerceptionData? perception; DateOnly oldDue; decimal taxable, exempt, unaffected, igv, total, igvRate;
        await using (var q = new NpgsqlCommand("select i.order_id, i.partner_id, i.due_date, i.taxable, i.exempt, i.unaffected, i.igv, i.total, o.igv_rate, i.detraction_code, i.detraction_percent, i.detraction_amount, i.detraction_details::text, i.perception_regime, i.perception_rate, i.perception_amount from sales.invoices i join sales.orders o on o.id = i.order_id where i.id = @id", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var rd = await q.ExecuteReaderAsync(ct);
            await rd.ReadAsync(ct);
            orderId = rd.GetGuid(0); partnerId = rd.GetGuid(1); oldDue = rd.GetFieldValue<DateOnly>(2);
            taxable = rd.GetDecimal(3); exempt = rd.GetDecimal(4); unaffected = rd.GetDecimal(5); igv = rd.GetDecimal(6); total = rd.GetDecimal(7); igvRate = rd.GetDecimal(8);
            detraction = rd.IsDBNull(9) ? null
                : rd.IsDBNull(12) ? new(rd.GetString(9), rd.GetDecimal(10), rd.GetDecimal(11))
                : JsonSerializer.Deserialize<DetractionData>(rd.GetString(12));
            perception = rd.IsDBNull(13) ? null : new(rd.GetString(13), PerceptionRegimes.Find(rd.GetString(13))!.ChargeCode, rd.GetDecimal(14), total, rd.GetDecimal(15));
        }
        if (detraction is not null && isBoleta) return Problem(409, "El comprobante tiene detracción: reemítalo con serie de factura.");
        var due = r.DueDate ?? (oldDue < issue ? issue : oldDue);
        if (due < issue) return Problem(400, "El vencimiento no puede ser anterior a la emisión.");
        if (perception is not null && due != issue) return Problem(409, "El comprobante lleva percepción: reemítalo al contado (vencimiento igual a la emisión).");

        // Se toman los datos actuales del cliente: lo habitual es reemitir después de corregirlos.
        var p = await partners.GetAsync(c, partnerId, ct);
        if (p is null) return Problem(409, "El cliente ya no existe.");
        if (!isBoleta && (p.DocType != "6" || !PeruDocuments.IsValidRuc(p.DocNumber)))
            return Problem(409, "Una factura requiere un cliente con RUC válido. Para clientes con DNI u otro documento emita una boleta (serie B).");
        if (isBoleta && (p.DocType == "0" || string.IsNullOrWhiteSpace(p.DocNumber)))
        {
            var limit = await pars.GetAsync(c, SalesParameters.BoletaIdThreshold, issue, ct);
            if (limit is null || !decimal.TryParse(limit.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var max))
                return Problem(409, "Falta configurar el monto desde el que la boleta identifica al adquirente. Complete la configuración de ventas.");
            if (total > max) return Problem(409, $"Una boleta mayor a {max.ToString("0.00", CultureInfo.InvariantCulture)} debe identificar al adquirente con su documento.");
        }

        await numbering.EnsureAsync(c, tx, "sales.invoice", seriesCode, ct);
        var issued = await numbering.NextAsync(c, tx, "sales.invoice", seriesCode, ct);
        var number = issued.Formatted;
        var user = CurrentUser.Id(ctx);

        var (reposted, journalError) = await RepostAsync(c, tx, journal, old, number, $"{docName} {number} — {p.Name}",
            JournalDocument.For(p.DocType, p.DocNumber, docCode, number, issue, due), user, ct);
        if (reposted is null) return Problem(409, $"Contabilidad: {journalError}");
        // Antes de insertar el nuevo: un pedido admite un solo comprobante sin revertir.
        await MarkReplacedAsync(c, tx, id, $"{old.Reason}. Reemplazado por {number}", reposted.Contra, user, ct);

        var newId = Guid.NewGuid();
        await using (var ins = new NpgsqlCommand("""
            insert into sales.invoices(id, number, order_id, partner_id, partner_name, partner_doc_type, partner_doc_number, issue_date, due_date, taxable, exempt, unaffected, igv, total,
                                       cost_of_sales, journal_entry_id, journal_number, inventory_movement_id, inventory_number, created_by, doc_type_code, replaces_id, operation_date, detraction_code, detraction_percent, detraction_amount, detraction_details, perception_regime, perception_rate, perception_amount, is_advance, advance_total, currency_code, exchange_rate)
            select @new, @num, order_id, partner_id, @pn, @pdt, @pdn, @d, @due, taxable, exempt, unaffected, igv, total,
                   cost_of_sales, @je, @jn, inventory_movement_id, inventory_number, @by, @dtc, id, @op, detraction_code, detraction_percent, detraction_amount, detraction_details, perception_regime, perception_rate, perception_amount, is_advance, advance_total, currency_code, exchange_rate
            from sales.invoices where id = @id
            """, c, tx))
        {
            ins.Parameters.AddWithValue("new", newId); ins.Parameters.AddWithValue("num", number); ins.Parameters.AddWithValue("id", id);
            ins.Parameters.AddWithValue("pn", p.Name); ins.Parameters.AddWithValue("pdt", p.DocType); ins.Parameters.AddWithValue("pdn", (object?)p.DocNumber ?? DBNull.Value);
            ins.Parameters.AddWithValue("d", issue); ins.Parameters.AddWithValue("due", due); ins.Parameters.AddWithValue("op", old.OperationDate);
            ins.Parameters.AddWithValue("je", reposted.Entry.Id); ins.Parameters.AddWithValue("jn", reposted.Entry.Number); ins.Parameters.AddWithValue("dtc", docCode);
            ins.Parameters.AddWithValue("by", (object?)user ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await using (var il = new NpgsqlCommand("""
            insert into sales.invoice_lines(invoice_id, line_no, item_code, description, quantity, unit_price, discount_pct, affectation, net_amount, cost_value)
            select @new, line_no, item_code, description, quantity, unit_price, discount_pct, affectation, net_amount, cost_value from sales.invoice_lines where invoice_id = @id
            """, c, tx))
        {
            il.Parameters.AddWithValue("new", newId); il.Parameters.AddWithValue("id", id);
            await il.ExecuteNonQueryAsync(ct);
        }

        await using (var ap = new NpgsqlCommand("""
            insert into sales.advance_applications(invoice_id, advance_invoice_id, affectation, base_amount, igv, total)
            select @new, advance_invoice_id, affectation, base_amount, igv, total from sales.advance_applications where invoice_id = @id
            """, c, tx))
        {
            ap.Parameters.AddWithValue("new", newId); ap.Parameters.AddWithValue("id", id);
            await ap.ExecuteNonQueryAsync(ct);
        }
        var prepaid = await Advances.PrepaidAsync(c, tx, newId, ct);
        bool isAdvance;
        await using (var q = new NpgsqlCommand("select is_advance from sales.invoices where id = @id", c, tx))
        {
            q.Parameters.AddWithValue("id", newId);
            isAdvance = (bool)(await q.ExecuteScalarAsync(ct))!;
        }
        string currency;
        await using (var q = new NpgsqlCommand("select currency_code from sales.invoices where id = @id", c, tx))
        {
            q.Parameters.AddWithValue("id", newId);
            currency = (string)(await q.ExecuteScalarAsync(ct))!;
        }
        var xmlLines = new List<EInvoiceLine>();
        if (isAdvance)
        {
            await using var q = new NpgsqlCommand("select description, affectation, net_amount from sales.invoice_lines where invoice_id = @id and line_no = 1", c, tx);
            q.Parameters.AddWithValue("id", newId);
            await using var rd = await q.ExecuteReaderAsync(ct);
            await rd.ReadAsync(ct);
            xmlLines.Add(new(1, "ANTICIPO", rd.GetString(0), "NIU", 1m, rd.GetDecimal(2), 0m, rd.GetString(1), rd.GetDecimal(2)));
        }
        else xmlLines.AddRange((await Store.LinesAsync(c, tx, orderId, ct)).Select(l => new EInvoiceLine(l.LineNo, l.ItemCode, l.Description, l.Uom, l.Qty, l.Price, l.Disc, l.Aff, l.Net)));
        var prep = await einv.PrepareAsync(c, tx, newId, new(docCode, seriesCode, issued.Number, issue, TimeOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)), due > issue ? due : null, currency, perception is not null ? "2001" : Detractions.Find(detraction?.Code)?.OperationType ?? "0101",
            new(p.DocType, string.IsNullOrWhiteSpace(p.DocNumber) ? "-" : p.DocNumber, p.Name), igvRate, taxable, exempt, unaffected, igv, total, due > issue,
            xmlLines, Detraction: detraction, Perception: perception, Prepaid: prepaid.Count == 0 ? null : prepaid), ct);
        if (!prep.Ok) return Problem(409, $"Facturación electrónica: {prep.Error}");
        // El saldo (y lo ya cobrado) pasa al comprobante nuevo.
        await openItems.ReplaceAsync(c, tx, id, new(newId, docCode, number, issue, due, p.Name, p.DocType, p.DocNumber), ct);
        await audit.WriteAsync(c, tx, ctx, "sales.reissue", "sales_invoice", newId.ToString(), new { number, replaces = old.Number, old.Reason, journal = reposted.Entry.Number }, ct);
        await tx.CommitAsync(ct);
        try { await einv.SendAsync(c, newId, ct); } catch (Exception e) when (e is not OperationCanceledException) { /* el estado del comprobante ya refleja el error */ }
        return Results.Created($"/api/sales/invoices/{newId}", await WithElectronic(c, einv, newId, ct));
    }

    private static async Task<IResult> ReissueNote(Guid id, ReissueRequest r, HttpContext ctx, NpgsqlConnection c, INumberSeries numbering, IJournalPosting journal,
        IAuditWriter audit, IElectronicInvoicing einv, IOpenItems openItems)
    {
        var ct = ctx.RequestAborted;
        await using var tx = await c.BeginTransactionAsync(ct);
        var (old, error) = await LoadRejectedAsync(true, id, c, tx, einv, ct);
        if (old is null) return error!;

        Guid invoiceId; string docType, reasonCode, reason; decimal taxable, exempt, unaffected, igv, total;
        await using (var q = new NpgsqlCommand("select invoice_id, doc_type_code, reason_code, reason, taxable, exempt, unaffected, igv, total from sales.notes where id = @id", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var rd = await q.ExecuteReaderAsync(ct);
            await rd.ReadAsync(ct);
            invoiceId = rd.GetGuid(0); docType = rd.GetString(1); reasonCode = rd.GetString(2); reason = rd.GetString(3);
            taxable = rd.GetDecimal(4); exempt = rd.GetDecimal(5); unaffected = rd.GetDecimal(6); igv = rd.GetDecimal(7); total = rd.GetDecimal(8);
        }
        var (inv, _) = await LoadOriginalAsync(c, tx, invoiceId, ct);
        var original = await einv.GetAsync(c, invoiceId, ct);
        if (original is not { Status: EDocStatuses.Accepted, VoidedAt: null, VoidPending: false }) return Problem(409, "El comprobante que modifica la nota ya no está vigente.");

        var credit = docType == Sunat.CreditNoteCode;
        var seriesCode = r.SeriesCode ?? old.Series;
        var letter = inv!.DocTypeCode == Sunat.BoletaCode ? 'B' : 'F';
        if (!InvoiceSeries().IsMatch(seriesCode) || seriesCode[0] != letter) return Problem(400, $"La serie de la nota debe empezar con {letter}, como el comprobante que modifica.");
        var (issue, dateError) = ReissueDate(r.IssueDate, old.IssueDate);
        if (dateError is not null) return Problem(400, dateError);

        var series = credit ? "sales.credit_note" : "sales.debit_note";
        await numbering.EnsureAsync(c, tx, series, seriesCode, ct);
        var issued = await numbering.NextAsync(c, tx, series, seriesCode, ct);
        var number = issued.Formatted;
        var user = CurrentUser.Id(ctx);

        var (reposted, journalError) = await RepostAsync(c, tx, journal, old, number, $"{(credit ? "Nota de crédito" : "Nota de débito")} {number} — {inv.PartnerName}",
            JournalDocument.For(inv.PartnerDocType, inv.PartnerDocNumber, docType, number, issue), user, ct);
        if (reposted is null) return Problem(409, $"Contabilidad: {journalError}");
        await MarkReplacedAsync(c, tx, id, $"{old.Reason}. Reemplazado por {number}", reposted.Contra, user, ct);

        var newId = Guid.NewGuid();
        await using (var ins = new NpgsqlCommand("""
            insert into sales.notes(id, doc_type_code, number, invoice_id, reason_code, reason, issue_date, taxable, exempt, unaffected, igv, total, cost_of_sales,
                                    journal_entry_id, journal_number, inventory_movement_id, inventory_number, created_by, replaces_id, operation_date, currency_code, exchange_rate)
            select @new, doc_type_code, @num, invoice_id, reason_code, reason, @d, taxable, exempt, unaffected, igv, total, cost_of_sales,
                   @je, @jn, inventory_movement_id, inventory_number, @by, id, @op, currency_code, exchange_rate
            from sales.notes where id = @id
            """, c, tx))
        {
            ins.Parameters.AddWithValue("new", newId); ins.Parameters.AddWithValue("num", number); ins.Parameters.AddWithValue("id", id);
            ins.Parameters.AddWithValue("d", issue); ins.Parameters.AddWithValue("op", old.OperationDate);
            ins.Parameters.AddWithValue("je", reposted.Entry.Id); ins.Parameters.AddWithValue("jn", reposted.Entry.Number); ins.Parameters.AddWithValue("by", (object?)user ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await using (var il = new NpgsqlCommand("""
            insert into sales.note_lines(note_id, line_no, invoice_line_no, item_code, description, uom_code, quantity, returned_qty, unit_value, affectation, net_amount, cost_value)
            select @new, line_no, invoice_line_no, item_code, description, uom_code, quantity, returned_qty, unit_value, affectation, net_amount, cost_value from sales.note_lines where note_id = @id
            """, c, tx))
        {
            il.Parameters.AddWithValue("new", newId); il.Parameters.AddWithValue("id", id);
            await il.ExecuteNonQueryAsync(ct);
        }

        string currency;
        await using (var q = new NpgsqlCommand("select currency_code from sales.notes where id = @id", c, tx))
        {
            q.Parameters.AddWithValue("id", newId);
            currency = (string)(await q.ExecuteScalarAsync(ct))!;
        }
        var lines = new List<EInvoiceLine>();
        await using (var q = new NpgsqlCommand("select line_no, item_code, description, uom_code, quantity, unit_value, affectation, net_amount from sales.note_lines where note_id = @id order by line_no", c, tx))
        {
            q.Parameters.AddWithValue("id", newId);
            await using var rd = await q.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
                lines.Add(new(rd.GetInt32(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), rd.GetDecimal(4), rd.GetDecimal(5), 0m, rd.GetString(6), rd.GetDecimal(7)));
        }
        var prep = await einv.PrepareAsync(c, tx, newId, new(docType, seriesCode, issued.Number, issue, TimeOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)), null, currency, "0101",
            new(inv.PartnerDocType, string.IsNullOrWhiteSpace(inv.PartnerDocNumber) ? "-" : inv.PartnerDocNumber, inv.PartnerName), inv.IgvRate, taxable, exempt, unaffected, igv, total, false,
            lines, new(inv.DocTypeCode, inv.Number, reasonCode, reason)), ct);
        if (!prep.Ok) return Problem(409, $"Facturación electrónica: {prep.Error}");
        await openItems.ReplaceAsync(c, tx, id, new(newId, docType, number, issue, null, inv.PartnerName, inv.PartnerDocType, inv.PartnerDocNumber), ct);
        await audit.WriteAsync(c, tx, ctx, "sales.reissue", "sales_note", newId.ToString(), new { number, replaces = old.Number, old.Reason, journal = reposted.Entry.Number }, ct);
        await tx.CommitAsync(ct);
        try { await einv.SendAsync(c, newId, ct); } catch (Exception e) when (e is not OperationCanceledException) { /* el estado del comprobante ya refleja el error */ }
        return Results.Created($"/api/sales/notes/{newId}", await NoteWithElectronic(c, einv, newId, ct));
    }
}
