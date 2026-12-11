using NovaERP.Modules.Treasury.Contracts;
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Sales.Contracts;

namespace NovaERP.Modules.Sales;

/// <summary>
/// Notas de crédito y débito. Una nota de crédito revierte (total o parcialmente) la venta y, si el motivo implica devolución, repone el stock
/// al costo con el que salió. Una nota de débito aumenta la deuda del cliente. Todo en una sola transacción con su comprobante electrónico.
/// </summary>
internal static partial class Endpoints
{
    private sealed record Original(Guid Id, string DocTypeCode, string Number, Guid PartnerId, string PartnerName, string PartnerDocType, string? PartnerDocNumber,
        DateOnly IssueDate, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, decimal IgvRate, bool IsAdvance, decimal AdvanceTotal, string Currency, decimal Rate, decimal PerceptionRate);
    private sealed record OriginalLine(int LineNo, Guid ItemId, string ItemCode, string Description, string Uom, Guid? WarehouseId, string Kind,
        decimal Qty, string Aff, decimal Net, decimal Cost, decimal UsedQty, decimal UsedNet);
    private sealed record NewLine(OriginalLine? Source, string ItemCode, string Description, string Uom, decimal Qty, decimal ReturnedQty, decimal UnitValue, string Aff, decimal Net);

    private static decimal R2(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero);

    private static void MapNotes(RouteGroupBuilder g)
    {
        g.MapPost("/invoices/{id:guid}/credit-notes", (Guid id, NoteRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, INumberSeries numbering,
                IInventoryPosting inventory, IJournalPosting journal, IAuditWriter audit, IElectronicInvoicing einv, IOpenItems openItems, IAccountingBooks books) =>
            db.RunAsync(ctx, c => CreateNote(Sunat.CreditNoteCode, id, r, ctx, c, pars, numbering, inventory, journal, audit, einv, openItems, books))).RequireAuthorization(SalesPermissions.Invoice);

        g.MapPost("/invoices/{id:guid}/debit-notes", (Guid id, NoteRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, INumberSeries numbering,
                IInventoryPosting inventory, IJournalPosting journal, IAuditWriter audit, IElectronicInvoicing einv, IOpenItems openItems, IAccountingBooks books) =>
            db.RunAsync(ctx, c => CreateNote(Sunat.DebitNoteCode, id, r, ctx, c, pars, numbering, inventory, journal, audit, einv, openItems, books))).RequireAuthorization(SalesPermissions.Invoice);

        g.MapGet("/notes/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db, IElectronicInvoicing einv) =>
            db.RunAsync(ctx, async c => await NoteWithElectronic(c, einv, id, ctx.RequestAborted) is { } n ? Results.Ok(n) : Results.NotFound())).RequireAuthorization(SalesPermissions.Read);
    }

    private static async Task<NoteDto?> NoteWithElectronic(NpgsqlConnection c, IElectronicInvoicing einv, Guid id, CancellationToken ct)
    {
        var dto = await Store.NoteAsync(c, id, ct);
        if (dto is null) return null;
        return await einv.GetAsync(c, id, ct) is { } e ? dto with { Electronic = Status(e) } : dto;
    }

    private static ElectronicStatusDto Status(ElectronicDocInfo e) => new(e.Id, e.Status, e.ResponseCode, e.ResponseDescription, e.Environment, e.Attempts, e.LastError, e.VoidedAt, e.VoidPending);

    private static async Task<(Original? Invoice, List<OriginalLine> Lines)> LoadOriginalAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CancellationToken ct)
    {
        Original? inv;
        await using (var cmd = new NpgsqlCommand("""
            select i.id, i.doc_type_code, i.number, i.partner_id, i.partner_name, i.partner_doc_type, i.partner_doc_number, i.issue_date, i.taxable, i.exempt, i.unaffected, i.igv, i.total, o.igv_rate, i.is_advance, i.advance_total, i.currency_code, i.exchange_rate, coalesce(i.perception_rate, 0)
            from sales.invoices i join sales.orders o on o.id = i.order_id where i.id = @id for update of i
            """, c, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return (null, []);
            inv = new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetGuid(3), r.GetString(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.GetFieldValue<DateOnly>(7),
                r.GetDecimal(8), r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13), r.GetBoolean(14), r.GetDecimal(15), r.GetString(16), r.GetDecimal(17), r.GetDecimal(18));
        }
        var lines = new List<OriginalLine>();
        await using (var cmd = new NpgsqlCommand("""
            select il.line_no, ol.item_id, il.item_code, il.description, ol.uom_code, ol.warehouse_id, case when i.is_advance then 'service' else ol.kind end, il.quantity, il.affectation, il.net_amount, il.cost_value,
                   coalesce(u.qty, 0), coalesce(u.net, 0)
            from sales.invoice_lines il
            join sales.invoices i on i.id = il.invoice_id
            join sales.order_lines ol on ol.order_id = i.order_id and ol.line_no = il.line_no
            left join lateral (select sum(nl.returned_qty) as qty, sum(nl.net_amount) as net from sales.note_lines nl join sales.notes n on n.id = nl.note_id
                               where n.invoice_id = i.id and n.doc_type_code = '07' and nl.invoice_line_no = il.line_no
                                 and not exists (select 1 from sales.voidings v where v.source_id = n.id)) u on true
            where il.invoice_id = @id order by il.line_no
            """, c, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                lines.Add(new(r.GetInt32(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetGuid(5), r.GetString(6), r.GetDecimal(7),
                    r.GetString(8), r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12)));
        }
        return (inv, lines);
    }

    /// <summary>Líneas de una nota de crédito: total (todas), por cantidad devuelta o por importe rebajado; nunca más de lo que queda de cada línea.</summary>
    private static (List<NewLine> Lines, string? Error) CreditLines(NoteRequest r, IReadOnlyList<OriginalLine> original)
    {
        var result = new List<NewLine>();
        NewLine Line(OriginalLine o, decimal qty, decimal returned, decimal net) =>
            new(o, o.ItemCode, o.Description, o.Uom, qty, returned, decimal.Round(net / qty, 6, MidpointRounding.AwayFromZero), o.Aff, net);

        if (NoteReasons.IsTotal(r.ReasonCode))
        {
            if (original.Any(o => o.UsedNet > 0 || o.UsedQty > 0)) return ([], "El comprobante ya tiene notas de crédito: ajuste el saldo con devoluciones o rebajas por ítem.");
            if (r.Lines is { Count: > 0 }) return ([], "Una anulación o devolución total no lleva detalle: se toman todas las líneas.");
            result.AddRange(original.Where(o => o.Net > 0).Select(o => Line(o, o.Qty, o.Qty, o.Net)));
            return (result, null);
        }

        if (r.Lines is not { Count: > 0 }) return ([], "Indique las líneas a ajustar.");
        if (r.Lines.Select(l => l.InvoiceLineNo).Distinct().Count() != r.Lines.Count) return ([], "No repita líneas del comprobante.");
        foreach (var l in r.Lines)
        {
            var o = original.FirstOrDefault(x => x.LineNo == l.InvoiceLineNo);
            if (o is null) return ([], $"La línea {l.InvoiceLineNo} no existe en el comprobante.");
            var netLeft = o.Net - o.UsedNet;
            if (netLeft <= 0) return ([], $"La línea {o.LineNo} ya fue ajustada por completo.");
            if (r.ReasonCode == NoteReasons.ItemReturn)
            {
                var qtyLeft = o.Qty - o.UsedQty;
                if (l.Quantity is not { } q || q <= 0 || decimal.Round(q, 4) != q || q > qtyLeft) return ([], $"Línea {o.LineNo}: cantidad a devolver inválida (quedan {qtyLeft.ToString("0.####", CultureInfo.InvariantCulture)}).");
                var net = q == qtyLeft ? netLeft : Math.Min(R2(o.Net * q / o.Qty), netLeft);
                result.Add(Line(o, q, q, net));
            }
            else
            {
                if (l.Amount is not { } a || a <= 0 || R2(a) != a || a > netLeft) return ([], $"Línea {o.LineNo}: importe a rebajar inválido (quedan {netLeft.ToString("0.00", CultureInfo.InvariantCulture)} sin IGV).");
                result.Add(new(o, o.ItemCode, o.Description, "ZZ", 1m, 0m, a, o.Aff, a));
            }
        }
        return (result, null);
    }

    private static (List<NewLine> Lines, string? Error) DebitLines(NoteRequest r)
    {
        if (r.Lines is not { Count: > 0 } || r.Lines.Count > 50) return ([], "Indique de 1 a 50 conceptos.");
        var result = new List<NewLine>();
        var n = 0;
        foreach (var l in r.Lines)
        {
            n++;
            var text = l.Description?.Trim();
            if (string.IsNullOrEmpty(text) || text.Length > 250) return ([], $"Concepto {n}: la descripción es obligatoria (máx. 250 caracteres).");
            if (l.Amount is not { } a || a <= 0 || R2(a) != a || a > 99_999_999m) return ([], $"Concepto {n}: importe inválido (mayor que cero, 2 decimales).");
            var aff = l.Affectation ?? (r.ReasonCode == NoteReasons.Penalty ? TaxAff.Unaffected : TaxAff.Taxed);
            if (aff is not (TaxAff.Taxed or TaxAff.Exempt or TaxAff.Unaffected)) return ([], $"Concepto {n}: afectación inválida.");
            if (r.ReasonCode == NoteReasons.Penalty && aff != TaxAff.Unaffected) return ([], "Las notas de débito por penalidades se emiten como operaciones inafectas.");
            result.Add(new(null, $"ND-{r.ReasonCode}", text, "ZZ", 1m, 0m, a, aff, a));
        }
        return (result, null);
    }

    private static async Task<IResult> CreateNote(string docType, Guid invoiceId, NoteRequest r, HttpContext ctx, NpgsqlConnection c, IParameters pars, INumberSeries numbering,
        IInventoryPosting inventory, IJournalPosting journal, IAuditWriter audit, IElectronicInvoicing einv, IOpenItems openItems, IAccountingBooks books)
    {
        var ct = ctx.RequestAborted;
        var credit = docType == Sunat.CreditNoteCode;
        var reasons = credit ? NoteReasons.Credit : NoteReasons.Debit;
        if (r.ReasonCode is null || !reasons.ContainsKey(r.ReasonCode)) return Problem(400, $"Motivo no admitido. Use: {string.Join(", ", reasons.Select(x => x.Key + " " + x.Value))}.");
        var reason = r.Reason?.Trim() ?? "";
        if (reason.Length is 0 or > 250) return Problem(400, "El sustento de la nota es obligatorio (máx. 250 caracteres).");
        if (r.SeriesCode is null || !InvoiceSeries().IsMatch(r.SeriesCode)) return Problem(400, "Serie inválida: F o B (según el comprobante que modifica) más tres letras o dígitos.");
        var issue = r.IssueDate ?? Today;
        if (issue > Today) return Problem(400, "La fecha de emisión no puede ser futura.");

        await using var tx = await c.BeginTransactionAsync(ct);
        var (inv, original) = await LoadOriginalAsync(c, tx, invoiceId, ct);
        if (inv is null) return Results.NotFound();
        var letter = inv.DocTypeCode == Sunat.BoletaCode ? 'B' : 'F';
        if (r.SeriesCode[0] != letter) return Problem(400, $"La serie de la nota debe empezar con {letter}, como el comprobante que modifica.");
        if (issue < inv.IssueDate) return Problem(400, "La nota no puede tener fecha anterior al comprobante.");
        var electronic = await einv.GetAsync(c, invoiceId, ct);
        if (electronic is { VoidedAt: not null } or { VoidPending: true }) return Problem(409, "El comprobante está anulado o en proceso de anulación.");
        if (electronic?.Status != EDocStatuses.Accepted)
            return Problem(409, "Solo se emiten notas sobre comprobantes ya aceptados" + (letter == 'B' ? " (informe la boleta en el resumen diario)." : "."));

        if (credit && inv.AdvanceTotal > 0) return Problem(409, "Las notas de crédito sobre una factura que descontó anticipos aún no se soportan: anúlela dentro del plazo.");
        if (inv.IsAdvance)
        {
            if (!credit || !NoteReasons.IsTotal(r.ReasonCode)) return Problem(409, "Un anticipo solo admite una nota de crédito total (devolución del anticipo).");
            if (await Advances.AppliedAsync(c, tx, invoiceId, ct)) return Problem(409, "El anticipo ya está descontado en una factura: anule primero esa factura.");
        }

        var (lines, lineError) = credit ? CreditLines(r, original) : DebitLines(r);
        if (lineError is not null) return Problem(409, lineError);

        // Importes. El IGV se calcula sobre la base; si la nota de crédito completa el saldo, toma el IGV restante para no dejar céntimos sueltos.
        var taxable = lines.Where(l => l.Aff == TaxAff.Taxed).Sum(l => l.Net);
        var exempt = lines.Where(l => l.Aff == TaxAff.Exempt).Sum(l => l.Net);
        var unaffected = lines.Where(l => l.Aff == TaxAff.Unaffected).Sum(l => l.Net);
        var igv = R2(taxable * inv.IgvRate);
        if (credit && original.All(o => o.UsedNet + lines.Where(l => l.Source!.LineNo == o.LineNo).Sum(l => l.Net) == o.Net))
        {
            await using var q = new NpgsqlCommand("select coalesce(sum(igv), 0) from sales.notes n where n.invoice_id = @i and n.doc_type_code = '07' and not exists (select 1 from sales.voidings v where v.source_id = n.id)", c, tx);
            q.Parameters.AddWithValue("i", invoiceId);
            igv = inv.Igv - (decimal)(await q.ExecuteScalarAsync(ct))!;
        }
        var total = taxable + exempt + unaffected + igv;
        if (total <= 0) return Problem(409, "El importe de la nota debe ser mayor que cero.");

        // Percepción, detracción y retención del comprobante (decisión A5): lo aún no cobrado ni depositado se ajusta; lo ya cobrado o depositado no se devuelve.
        decimal perceptionCut = 0, detractionCut = 0;
        var regimeWarnings = new List<string>();
        if (credit && inv.Currency == "PEN" && await openItems.RegimesAsync(c, tx, invoiceId, ct) is { } st && st.Gross > 0)
        {
            string M(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);
            if (st.Perception > 0 || st.PerceptionCollected > 0)
            {
                var pending = R2(st.Perception * Math.Max(st.Balance, 0) / st.Gross);
                var wanted = R2(total * inv.PerceptionRate);
                perceptionCut = Math.Min(pending, wanted);
                var collected = st.PerceptionCollected + (st.Perception - pending);
                if (collected > 0 && perceptionCut < wanted || st.PerceptionCollected > 0)
                    regimeWarnings.Add($"Esta factura tuvo percepción cobrada por S/ {M(collected)}: no se devuelve (RS 058-2006/SUNAT, art. 3.2); el cliente la aplica a su IGV.");
            }
            if (st.Detraction > 0)
            {
                var after = Math.Max(st.Gross - total, 0);
                var renewed = Math.Max(st.DetractionDeposited, decimal.Round(st.Detraction * after / st.Gross, 0, MidpointRounding.AwayFromZero));
                detractionCut = Math.Max(st.Detraction - renewed, 0);
                if (detractionCut > 0) regimeWarnings.Add($"La detracción pendiente baja de S/ {M(st.Detraction)} a S/ {M(st.Detraction - detractionCut)} sobre el saldo ajustado.");
                if (st.DetractionDeposited > 0)
                    regimeWarnings.Add($"Hay un depósito de detracción de S/ {M(st.DetractionDeposited)} que no se devuelve por la nota: úselo para pagar tributos o solicite su libre disposición a SUNAT y traspáselo.");
            }
            if (st.RetentionApplied > 0)
                regimeWarnings.Add($"El cliente retuvo S/ {M(st.RetentionApplied)} del IGV de esta factura: la retención no se devuelve y se descuenta de futuras retenciones.");
            var left = st.Balance - total - perceptionCut;
            if (left < 0) regimeWarnings.Add($"El cliente queda con saldo a favor de S/ {M(-left)}: devuélvalo desde Tesorería o aplíquelo a una venta futura.");
        }

        // Cuentas contables.
        async Task<string?> Acc(string key) => (await pars.GetAsync(c, key, issue, ct))?.Value;
        var receivable = await Acc(SalesParameters.Receivable);
        var revGoods = await Acc(SalesParameters.RevenueGoods);
        var revServ = await Acc(SalesParameters.RevenueServices);
        var igvAcc = await Acc(SalesParameters.Igv);
        var cogsAcc = await Acc(SalesParameters.Cogs);
        var invAcc = await Acc(SalesParameters.Inventory);
        if (inv.IsAdvance) revServ = await AdvanceAccountAsync(c, pars, issue, ct);
        // Cuenta de la nota de crédito según su motivo (decisión B7): devoluciones a 709, descuentos y disminuciones de valor a 741, anulaciones a ingresos
        // (a 709 si la venta es de un ejercicio anterior). Sin esas cuentas en el plan se mantienen las de ingresos.
        async Task<string?> Optional(string key, string code) => await Acc(key) ?? (await books.IsPostingAsync(c, code, ct) == true ? code : null);
        var warnings = new List<string>(regimeWarnings);
        string? goodsAcc = revGoods, servicesAcc = revServ;
        if (credit && !inv.IsAdvance)
        {
            var priorYear = inv.IssueDate.Year < issue.Year;
            if (r.ReasonCode is NoteReasons.TotalReturn or NoteReasons.ItemReturn || (r.ReasonCode == NoteReasons.Annulment && priorYear))
            { goodsAcc = await Optional(SalesParameters.Returns, "709") ?? revGoods; servicesAcc = await Optional(SalesParameters.ReturnsServices, "709") ?? revServ; }
            else if (r.ReasonCode is NoteReasons.ItemDiscount or NoteReasons.ValueDecrease)
            { goodsAcc = servicesAcc = await Optional(SalesParameters.DiscountsGranted, "741") ?? null; goodsAcc ??= revGoods; servicesAcc ??= revServ; }
            if (r.ReasonCode == NoteReasons.WrongRuc && priorYear) warnings.Add("La venta es de un ejercicio anterior: un error de ejercicios anteriores se trata según la NIC 8; consulte al contador.");
        }
        var otherIncome = r.ReasonCode == NoteReasons.Interest ? await Acc(SalesParameters.InterestIncome) : r.ReasonCode == NoteReasons.Penalty ? await Acc(SalesParameters.PenaltyIncome) : revGoods;
        var perceptionAcc = perceptionCut > 0 ? await Acc("tax.account.perception") ?? await books.ResolveAsync(c, IgvAccounts.Perception, ct) : null;
        if (new[] { receivable, revGoods, revServ, igvAcc, cogsAcc, invAcc }.Any(x => x is null) || (!credit && otherIncome is null))
            return Problem(409, "Faltan cuentas contables de ventas. Complete la configuración de ventas.");

        var noteId = Guid.NewGuid();
        var series = credit ? "sales.credit_note" : "sales.debit_note";
        await numbering.EnsureAsync(c, tx, series, r.SeriesCode, ct);
        var issued = await numbering.NextAsync(c, tx, series, r.SeriesCode, ct);
        var number = issued.Formatted;
        var docName = credit ? "Nota de crédito" : "Nota de débito";

        // Devolución de mercadería al costo con el que salió.
        var costByIndex = new Dictionary<int, decimal>();
        string? movNumber = null; Guid? movId = null;
        if (credit && NoteReasons.ReturnsStock(r.ReasonCode))
        {
            var returns = lines.Select((l, i) => (Line: l, Index: i)).Where(x => x.Line.Source!.Kind == "inventory").ToList();
            if (returns.Count > 0)
            {
                var draft = new MovementDraft("receipt", issue, $"{docName} {number}", "sales.credit_note", number,
                    returns.Select(x => new MovementLineDraft(x.Line.Source!.ItemId, x.Line.Source.WarehouseId!.Value, x.Line.ReturnedQty,
                        decimal.Round(x.Line.Source.Cost / x.Line.Source.Qty, 6, MidpointRounding.AwayFromZero))).ToList());
                var mv = await inventory.PostAsync(c, tx, draft, CurrentUser.Id(ctx), ct);
                if (!mv.Ok) return Problem(409, $"Inventario: {mv.Error}");
                movNumber = mv.Movement!.Number; movId = mv.Movement.Id;
                for (var i = 0; i < returns.Count; i++) costByIndex[returns[i].Index] = Math.Abs(mv.Movement.Lines[i].ValueDelta);
            }
        }
        var cost = costByIndex.Values.Sum();

        // Asiento.
        var jl = new List<JournalLineDraft>();
        if (credit)
        {
            var goods = lines.Where(l => l.Source!.Kind != "service").Sum(l => l.Net);
            var services = lines.Where(l => l.Source!.Kind == "service").Sum(l => l.Net);
            if (goods > 0) jl.Add(new(goodsAcc!, goods, 0, $"Anula/ajusta ventas de bienes {number}"));
            if (services > 0) jl.Add(new(servicesAcc!, services, 0, $"Anula/ajusta ventas de servicios {number}"));
            if (igv > 0) jl.Add(new(igvAcc!, igv, 0, $"IGV {number}"));
            jl.Add(new(receivable!, 0, total, $"{docName} {number}"));
            if (perceptionCut > 0)
            {
                // La percepción aún no cobrada deja de ser un pasivo (40113) y de ser exigible al cliente (1212).
                jl.Add(new(perceptionAcc!, perceptionCut, 0, $"Percepción no cobrada {number}"));
                jl.Add(new(receivable!, 0, perceptionCut, $"Percepción no cobrada {number}"));
            }
        }
        else
        {
            jl.Add(new(receivable!, total, 0, $"{docName} {number}"));
            jl.Add(new(otherIncome!, 0, total - igv, $"{reasons[r.ReasonCode]} {number}"));
            if (igv > 0) jl.Add(new(igvAcc!, 0, igv, $"IGV {number}"));
        }
        jl = ForeignCurrencies.ToLocal(jl, inv.Currency, inv.Rate, credit ? 0 : 1);         // al tipo de cambio del comprobante que modifica
        if (credit && cost > 0) { jl.Add(new(invAcc!, cost, 0, $"Retorno de existencias {number}")); jl.Add(new(cogsAcc!, 0, cost, $"Costo de ventas {number}")); }
        var sourceType = credit ? "sales.credit_note" : "sales.debit_note";
        var je = await journal.PostAsync(c, tx, new(issue, $"{docName} {number} — {inv.PartnerName}", sourceType, number, jl,
            JournalDocument.For(inv.PartnerDocType, inv.PartnerDocNumber, docType, number, issue)), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        await using (var ins = new NpgsqlCommand("""
            insert into sales.notes(id, doc_type_code, number, invoice_id, reason_code, reason, issue_date, taxable, exempt, unaffected, igv, total, cost_of_sales,
                                    journal_entry_id, journal_number, inventory_movement_id, inventory_number, created_by, currency_code, exchange_rate)
            values (@id, @t, @num, @inv, @rc, @why, @d, @tx, @ex, @un, @igv, @tot, @cost, @je, @jn, @mv, @mn, @by, @cur, @xr)
            """, c, tx))
        {
            ins.Parameters.AddWithValue("cur", inv.Currency); ins.Parameters.AddWithValue("xr", inv.Rate);
            ins.Parameters.AddWithValue("id", noteId); ins.Parameters.AddWithValue("t", docType); ins.Parameters.AddWithValue("num", number); ins.Parameters.AddWithValue("inv", invoiceId);
            ins.Parameters.AddWithValue("rc", r.ReasonCode); ins.Parameters.AddWithValue("why", reason); ins.Parameters.AddWithValue("d", issue);
            ins.Parameters.AddWithValue("tx", taxable); ins.Parameters.AddWithValue("ex", exempt); ins.Parameters.AddWithValue("un", unaffected);
            ins.Parameters.AddWithValue("igv", igv); ins.Parameters.AddWithValue("tot", total); ins.Parameters.AddWithValue("cost", cost);
            ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number); ins.Parameters.AddWithValue("mv", (object?)movId ?? DBNull.Value);
            ins.Parameters.AddWithValue("mn", (object?)movNumber ?? DBNull.Value); ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            await using var il = new NpgsqlCommand("insert into sales.note_lines(note_id, line_no, invoice_line_no, item_code, description, uom_code, quantity, returned_qty, unit_value, affectation, net_amount, cost_value) values (@n, @no, @src, @c, @d, @u, @q, @rq, @v, @a, @net, @cv)", c, tx);
            il.Parameters.AddWithValue("n", noteId); il.Parameters.AddWithValue("no", i + 1); il.Parameters.AddWithValue("src", (object?)l.Source?.LineNo ?? DBNull.Value);
            il.Parameters.AddWithValue("c", l.ItemCode); il.Parameters.AddWithValue("d", l.Description); il.Parameters.AddWithValue("u", l.Uom);
            il.Parameters.AddWithValue("q", l.Qty); il.Parameters.AddWithValue("rq", l.ReturnedQty); il.Parameters.AddWithValue("v", l.UnitValue);
            il.Parameters.AddWithValue("a", l.Aff); il.Parameters.AddWithValue("net", l.Net); il.Parameters.AddWithValue("cv", costByIndex.GetValueOrDefault(i));
            await il.ExecuteNonQueryAsync(ct);
        }

        // La nota de crédito reduce el saldo por cobrar del comprobante; la de débito lo aumenta.
        await openItems.AdjustAsync(c, tx, new(noteId, invoiceId, docType, number, issue, docType == Sunat.CreditNoteCode ? -(total + perceptionCut) : total, perceptionCut, detractionCut), ct);
        var prep = await einv.PrepareAsync(c, tx, noteId, new(docType, r.SeriesCode, issued.Number, issue, TimeOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)), null, inv.Currency, "0101",
            new(inv.PartnerDocType, string.IsNullOrWhiteSpace(inv.PartnerDocNumber) ? "-" : inv.PartnerDocNumber, inv.PartnerName), inv.IgvRate, taxable, exempt, unaffected, igv, total, false,
            lines.Select((l, i) => new EInvoiceLine(i + 1, l.ItemCode, l.Description, l.Uom, l.Qty, l.UnitValue, 0m, l.Aff, l.Net)).ToList(),
            new(inv.DocTypeCode, inv.Number, r.ReasonCode, reason)), ct);
        if (!prep.Ok) return Problem(409, $"Facturación electrónica: {prep.Error}");
        await audit.WriteAsync(c, tx, ctx, credit ? "sales.credit_note" : "sales.debit_note", "sales_note", noteId.ToString(), new { number, invoice = inv.Number, r.ReasonCode, total }, ct);
        await tx.CommitAsync(ct);
        try { await einv.SendAsync(c, noteId, ct); } catch (Exception e) when (e is not OperationCanceledException) { /* el estado del comprobante ya refleja el error */ }
        var created = await NoteWithElectronic(c, einv, noteId, ct);
        return Results.Created($"/api/sales/notes/{noteId}", created is not null && warnings.Count > 0 ? created with { Warnings = warnings } : created);
    }
}
