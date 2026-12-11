using NovaERP.BuildingBlocks.Persistence;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Purchasing;

/// <summary>Recepción de mercadería y factura del proveedor, cada una con su asiento en la misma transacción, y sus reversas.</summary>
internal static partial class Endpoints
{
    [GeneratedRegex("^[A-Z0-9]{1,4}$")] private static partial Regex SupplierSeries();
    [GeneratedRegex("^[0-9]{1,8}$")] private static partial Regex SupplierNumber();

    private static void MapDocuments(RouteGroupBuilder g)
    {
        MapSupplierNotes(g);
        MapAdvances(g);
        MapImports(g);
        MapExpenses(g);
        MapFreight(g);
        g.MapPost("/orders/{id:guid}/receipts", (Guid id, ReceiptRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, INumberSeries numbering, IInventoryPosting inventory, IJournalPosting journal, IAuditWriter audit, IExchangeRates rates) =>
            db.RunAsync(ctx, c => Receive(id, r, ctx, c, pars, numbering, inventory, journal, audit, rates))).RequireAuthorization(PurchasingPermissions.Receive);
        g.MapPost("/orders/{id:guid}/invoices", (Guid id, PurchaseInvoiceRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, IJournalPosting journal, IPartnerLookup partners, IOpenItems openItems, IAuditWriter audit, IExchangeRates rates, IAccountingBooks books) =>
            db.RunAsync(ctx, c => Bill(id, r, ctx, c, pars, journal, partners, openItems, audit, rates, books))).RequireAuthorization(PurchasingPermissions.Bill);
        g.MapPost("/receipts/{id:guid}/reverse", (Guid id, ReversePurchaseRequest r, HttpContext ctx, ITenantDatabase db, IInventoryPosting inventory, IJournalPosting journal, IAuditWriter audit) =>
            db.RunAsync(ctx, c => ReverseReceipt(id, r, ctx, c, inventory, journal, audit))).RequireAuthorization(PurchasingPermissions.Reverse);
        g.MapPost("/invoices/{id:guid}/reverse", (Guid id, ReversePurchaseRequest r, HttpContext ctx, ITenantDatabase db, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => ReverseInvoice(id, r, ctx, c, journal, openItems, audit))).RequireAuthorization(PurchasingPermissions.Reverse);

        g.MapGet("/invoices", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(await Store.InvoicePageAsync(c, ctx.Response, ListPage.From(ctx.Request), ctx.RequestAborted)))).RequireAuthorization(PurchasingPermissions.Read);
        g.MapGet("/invoices/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => await Store.InvoiceDtoAsync(c, id, ctx.RequestAborted) is { } d ? Results.Ok(d) : Results.NotFound())).RequireAuthorization(PurchasingPermissions.Read);
    }

    private static async Task<bool> FromImportAsync(NpgsqlConnection c, NpgsqlTransaction tx, string column, Guid id, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand($"select exists(select 1 from purchasing.imports where {column} = @id and reversed_at is null)", c, tx);
        q.Parameters.AddWithValue("id", id);
        return (bool)(await q.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Cantidades a procesar: las pedidas en la solicitud, validadas contra lo pendiente, o todo lo pendiente.</summary>
    private static (List<(OrderLineRow Line, decimal Quantity)> Lines, string? Error) Select(
        IReadOnlyList<OrderLineRow> candidates, IReadOnlyList<QuantityInput>? requested, Func<OrderLineRow, decimal> pending, string what)
    {
        if (requested is null) return (candidates.Where(l => pending(l) > 0).Select(l => (l, pending(l))).ToList(), null);
        if (requested.Select(q => q.LineNo).Distinct().Count() != requested.Count) return ([], "Hay líneas repetidas.");
        var result = new List<(OrderLineRow, decimal)>();
        foreach (var q in requested)
        {
            var line = candidates.FirstOrDefault(l => l.LineNo == q.LineNo);
            if (line is null) return ([], $"Línea {q.LineNo}: no admite {what}.");
            if (q.Quantity <= 0 || decimal.Round(q.Quantity, 4) != q.Quantity || q.Quantity > pending(line))
                return ([], $"Línea {q.LineNo}: cantidad inválida (pendiente: {pending(line):0.####}).");
            result.Add((line, q.Quantity));
        }
        return (result, null);
    }

    private static async Task<IResult> Receive(Guid orderId, ReceiptRequest r, HttpContext ctx, NpgsqlConnection c, IParameters pars, INumberSeries numbering,
        IInventoryPosting inventory, IJournalPosting journal, IAuditWriter audit, IExchangeRates rates)
    {
        var ct = ctx.RequestAborted;
        var date = r.Date ?? PeruTime.Today;
        if (date > PeruTime.Today) return Problem(400, "La fecha de recepción no puede ser futura.");
        if (r.Reference is { Length: > 50 }) return Problem(400, "La referencia es demasiado larga.");

        await using var tx = await c.BeginTransactionAsync(ct);
        var h = await Store.OrderAsync(c, tx, orderId, true, ct);
        if (h is null) return Results.NotFound();
        if (h.Status != PurchaseStatuses.Confirmed) return Problem(409, "Solo se recibe una orden confirmada (y aprobada, si lo requería).");
        if (date < h.IssueDate) return Problem(400, "La recepción no puede ser anterior a la orden.");

        var stock = (await Store.LinesAsync(c, tx, orderId, ct)).Where(l => l.IsStock).ToList();
        var (selected, error) = Select(stock, r.Lines, l => l.Qty - l.Received, "recepción");
        if (error is not null) return Problem(400, error);
        if (selected.Count == 0) return Problem(409, "No hay mercadería pendiente de recibir.");

        var purchases = (await pars.GetAsync(c, PurchasingParameters.Purchases, date, ct))?.Value;
        var variation = (await pars.GetAsync(c, PurchasingParameters.StockVariation, date, ct))?.Value;
        var inventoryAcc = (await pars.GetAsync(c, PurchasingParameters.Inventory, date, ct))?.Value;
        var notInvoiced = (await pars.GetAsync(c, PurchasingParameters.NotInvoiced, date, ct))?.Value;
        if (purchases is null || variation is null || inventoryAcc is null || notInvoiced is null) return Problem(409, "Faltan cuentas contables de compras. Complete la configuración de compras.");

        await numbering.EnsureAsync(c, tx, "purchasing.receipt", "RC", ct);
        var number = (await numbering.NextAsync(c, tx, "purchasing.receipt", "RC", ct)).Formatted;

        var (rate, noRate) = await RateAsync(c, rates, h.Currency, date, ct);
        if (noRate is not null) return Problem(409, noRate);
        var amounts = selected.Select(s => (s.Line, s.Quantity, Amount: PurchaseAmounts.Partial(s.Line.Net, s.Line.Qty, s.Line.Received, s.Line.ReceivedAmount, s.Quantity)))
            .Select(s => (s.Line, s.Quantity, s.Amount, Local: ForeignCurrencies.ToLocal(s.Amount, rate))).ToList();
        var mv = await inventory.PostAsync(c, tx, new MovementDraft("receipt", date, $"Compra {h.Number}", "purchasing.receipt", number,
            amounts.Select(a => new MovementLineDraft(a.Line.ItemId, a.Line.WarehouseId!.Value, a.Quantity, decimal.Round(a.Local / a.Quantity, 6, MidpointRounding.AwayFromZero), ValueDelta: a.Local)).ToList()),
            CurrentUser.Id(ctx), ct);
        if (!mv.Ok) return Problem(409, $"Inventario: {mv.Error}");

        var total = amounts.Sum(a => a.Amount);
        var local = amounts.Sum(a => a.Local);
        var value = mv.Movement!.Lines.Sum(l => l.ValueDelta);
        var jl = new List<JournalLineDraft>();
        var (fc, fa) = h.Currency == ForeignCurrencies.Local ? ((string?)null, (decimal?)null) : (h.Currency, total);
        if (local > 0) { jl.Add(new(purchases, local, 0, $"Compras {number}", ForeignCurrency: fc, ForeignAmount: fa)); jl.Add(new(notInvoiced, 0, local, $"Por facturar {h.Number}", ForeignCurrency: fc, ForeignAmount: fa)); }
        if (value > 0) { jl.Add(new(inventoryAcc, value, 0, $"Ingreso de existencias {number}")); jl.Add(new(variation, 0, value, $"Variación de existencias {number}")); }
        if (jl.Count == 0) return Problem(409, "El importe recibido es cero.");
        var je = await journal.PostAsync(c, tx, new(date, $"Recepción {number} — {h.PartnerName}", "purchasing.receipt", number, jl,
            JournalDocument.For(h.PartnerDocType, h.PartnerDocNumber, "00", number, date)), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        var id = Guid.NewGuid();
        await using (var ins = new NpgsqlCommand("insert into purchasing.receipts(id, number, order_id, date, reference, amount, journal_entry_id, journal_number, inventory_movement_id, inventory_number, created_by, exchange_rate) values (@id, @n, @o, @d, @ref, @a, @je, @jn, @mv, @mn, @by, @xr)", c, tx))
        {
            ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("n", number); ins.Parameters.AddWithValue("o", orderId); ins.Parameters.AddWithValue("d", date);
            ins.Parameters.AddWithValue("xr", rate);
            ins.Parameters.AddWithValue("ref", (object?)r.Reference?.Trim() ?? DBNull.Value); ins.Parameters.AddWithValue("a", total);
            ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number);
            ins.Parameters.AddWithValue("mv", mv.Movement.Id); ins.Parameters.AddWithValue("mn", mv.Movement.Number);
            ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        foreach (var a in amounts)
        {
            await using var il = new NpgsqlCommand("insert into purchasing.receipt_lines(receipt_id, line_no, quantity, amount, local_amount) values (@r, @n, @q, @a, @l)", c, tx);
            il.Parameters.AddWithValue("r", id); il.Parameters.AddWithValue("n", a.Line.LineNo); il.Parameters.AddWithValue("q", a.Quantity); il.Parameters.AddWithValue("a", a.Amount); il.Parameters.AddWithValue("l", a.Local);
            await il.ExecuteNonQueryAsync(ct);
        }
        await Store.RefreshStatusAsync(c, tx, h, ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.receive", "purchase_receipt", id.ToString(), new { number, order = h.Number, total, journal = je.Entry.Number, inventory = mv.Movement.Number }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/purchasing/orders/{orderId}", await Store.OrderDtoAsync(c, orderId, ct));
    }

    private static async Task<IResult> Bill(Guid orderId, PurchaseInvoiceRequest r, HttpContext ctx, NpgsqlConnection c, IParameters pars, IJournalPosting journal,
        IPartnerLookup partners, IOpenItems openItems, IAuditWriter audit, IExchangeRates rates, IAccountingBooks books)
    {
        var ct = ctx.RequestAborted;
        var series = r.Series?.Trim().ToUpperInvariant() ?? "";
        var docNumber = r.Number?.Trim() ?? "";
        if (!SupplierDocTypes.All.Contains(r.DocTypeCode)) return Problem(400, "Tipo de comprobante no admitido: factura (01) o recibo de servicios públicos (14).");
        if (!SupplierSeries().IsMatch(series)) return Problem(400, "Serie del comprobante inválida (hasta 4 letras o dígitos).");
        if (!SupplierNumber().IsMatch(docNumber) || long.Parse(docNumber) == 0) return Problem(400, "Número del comprobante inválido (hasta 8 dígitos).");
        if (r.IssueDate.Year < 2000 || r.IssueDate > PeruTime.Today) return Problem(400, "La fecha de emisión no puede ser futura.");
        var posting = r.PostingDate ?? PeruTime.Today;
        if (posting < r.IssueDate || posting > PeruTime.Today) return Problem(400, "La fecha de registro debe estar entre la emisión y hoy.");

        await using var tx = await c.BeginTransactionAsync(ct);
        var h = await Store.OrderAsync(c, tx, orderId, true, ct);
        if (h is null) return Results.NotFound();
        if (h.Status != PurchaseStatuses.Confirmed) return Problem(409, "Solo se factura una orden confirmada (y aprobada, si lo requería).");
        var partner = await partners.GetAsync(c, h.PartnerId, ct);
        if (r.DocTypeCode == SupplierDocTypes.Invoice && h.PartnerDocType != "6") return Problem(409, "Una factura requiere un proveedor con RUC.");

        var all = await Store.LinesAsync(c, tx, orderId, ct);
        var (selected, error) = Select(all, r.Lines, l => l.Billable, "facturación (lo recibido ya está facturado o aún no llegó)");
        if (error is not null) return Problem(400, error);
        if (selected.Count == 0) return Problem(409, "No hay nada por facturar: primero registre la recepción de la mercadería.");

        // Al completar lo recibido se usa exactamente el importe recibido, para saldar la cuenta de «por facturar».
        var lines = selected.Select(s => (s.Line, s.Quantity, Net: s.Line.IsStock && s.Line.Billed + s.Quantity >= s.Line.Received
            ? s.Line.ReceivedAmount - s.Line.BilledAmount
            : PurchaseAmounts.Partial(s.Line.Net, s.Line.Qty, s.Line.Billed, s.Line.BilledAmount, s.Quantity))).ToList();
        decimal Sum(string aff) => lines.Where(l => l.Line.Aff == aff).Sum(l => l.Net);
        decimal taxable = Sum("taxed"), exempt = Sum("exempt"), unaffected = lines.Sum(l => l.Net) - taxable - exempt;
        if (await IgvRateAsync(c, pars, r.IssueDate, ct) is not { } rate) return Problem(409, "Falta configurar la tasa del IGV.");
        var igv = PurchaseAmounts.R2(taxable * rate);
        if (r.Igv is { } stated)
        {
            if (stated < 0 || decimal.Round(stated, 2) != stated || Math.Abs(stated - igv) > 1.00m || (taxable == 0 && stated != 0))
                return Problem(400, $"El IGV indicado no corresponde: según las líneas es {igv:0.00}.");
            igv = stated;
        }
        // Anticipos que descuenta este comprobante (sin indicarlos: todos los pendientes). Los importes quedan netos.
        var pending = (await Advances.ListAsync(c, tx, orderId, ct)).Where(a => !a.Applied).ToList();
        var applied = r.AdvanceIds is null ? pending : pending.Where(a => r.AdvanceIds.Contains(a.Id)).ToList();
        if (r.AdvanceIds is not null && applied.Count != r.AdvanceIds.Distinct().Count()) return Problem(400, "Algún anticipo no está disponible para esta orden.");
        if (applied.Count > 0 && applied.Max(a => a.IssueDate) > r.IssueDate) return Problem(400, "La factura no puede tener fecha anterior a los anticipos que descuenta.");
        taxable -= applied.Sum(a => a.Taxable); exempt -= applied.Sum(a => a.Exempt); unaffected -= applied.Sum(a => a.Unaffected);
        igv -= applied.Sum(a => a.Igv);
        if (taxable < 0 || exempt < 0 || unaffected < 0 || igv < 0) return Problem(409, "Los anticipos elegidos superan lo que factura este comprobante: elija menos anticipos.");
        var total = taxable + exempt + unaffected + igv;
        if (total <= 0) return Problem(409, "El total del comprobante, descontados los anticipos, debe ser mayor que cero.");
        var completes = all.All(l => l.Billed + lines.Where(x => x.Line.LineNo == l.LineNo).Sum(x => x.Quantity) >= l.Qty);
        if (completes && applied.Count < pending.Count) return Problem(409, "Esta factura completa la orden: debe descontar todos sus anticipos.");
        var advanceBase = applied.Sum(a => a.Taxable + a.Exempt + a.Unaffected);
        var advanceAcc = applied.Count == 0 ? null : await AdvanceAccountAsync(c, pars, posting, ct);

        var notInvoiced = (await pars.GetAsync(c, PurchasingParameters.NotInvoiced, posting, ct))?.Value;
        var services = (await pars.GetAsync(c, PurchasingParameters.Services, posting, ct))?.Value;
        var igvAcc = (await pars.GetAsync(c, PurchasingParameters.Igv, posting, ct))?.Value;
        var payable = (await pars.GetAsync(c, PurchasingParameters.Payable, posting, ct))?.Value;
        if (notInvoiced is null || services is null || igvAcc is null || payable is null) return Problem(409, "Faltan cuentas contables de compras. Complete la configuración de compras.");

        var due = r.DueDate ?? r.IssueDate.AddDays(partner?.PaymentTermsDays ?? 0);
        if (due < r.IssueDate) return Problem(400, "El vencimiento no puede ser anterior a la emisión.");
        var number = $"{series}-{long.Parse(docNumber)}";
        await using (var dup = new NpgsqlCommand("select 1 from purchasing.invoices where partner_id = @p and doc_type_code = @t and series = @s and doc_number = @n and reversed_at is null", c, tx))
        {
            dup.Parameters.AddWithValue("p", h.PartnerId); dup.Parameters.AddWithValue("t", r.DocTypeCode); dup.Parameters.AddWithValue("s", series); dup.Parameters.AddWithValue("n", long.Parse(docNumber));
            if (await dup.ExecuteScalarAsync(ct) is not null) return Problem(409, $"El comprobante {number} de este proveedor ya está registrado.");
        }

        var (exchange, noRate) = await RateAsync(c, rates, h.Currency, r.IssueDate, ct);
        if (noRate is not null) return Problem(409, noRate);
        var foreign = h.Currency != ForeignCurrencies.Local;
        if (foreign && (!string.IsNullOrWhiteSpace(r.DetractionCode) || applied.Count > 0)) return Problem(409, "La detracción y los anticipos en moneda extranjera aún no se soportan.");
        // Soles de «por facturar» que salda cada línea: los de la recepción, no los del tipo de cambio de la factura.
        var cleared = lines.Select(l => !l.Line.IsStock || !foreign ? l.Net
            : l.Line.Billed + l.Quantity >= l.Line.Received ? l.Line.ReceivedLocal - l.Line.BilledLocal
            : PurchaseAmounts.Partial(l.Line.ReceivedLocal, l.Line.Received, l.Line.Billed, l.Line.BilledLocal, l.Quantity)).ToList();

        var jl = new List<JournalLineDraft>();
        var goods = lines.Where(l => l.Line.IsStock).Sum(l => l.Net);
        var other = lines.Where(l => !l.Line.IsStock).Sum(l => l.Net);
        JournalLineDraft Line(string account, decimal doc, decimal local, bool debit, string text) =>
            new(account, debit ? local : 0, debit ? 0 : local, text, ForeignCurrency: foreign ? h.Currency : null, ForeignAmount: foreign ? doc : null);
        var clearedGoods = lines.Select((l, i) => l.Line.IsStock ? cleared[i] : 0m).Sum();
        if (goods > 0) jl.Add(Line(notInvoiced, goods, clearedGoods, true, $"Mercadería facturada {h.Number}"));
        if (other > 0) jl.Add(Line(services, other, ForeignCurrencies.ToLocal(other, exchange), true, $"Servicios {number}"));
        if (igv > 0) jl.Add(Line(igvAcc, igv, ForeignCurrencies.ToLocal(igv, exchange), true, $"IGV {number}"));
        if (advanceBase > 0) jl.Add(new(advanceAcc!, 0, advanceBase, $"Aplica anticipos {number}"));
        jl.Add(Line(payable, total, ForeignCurrencies.ToLocal(total, exchange), false, $"Por pagar {number} — {h.PartnerName}"));
        // Diferencia de cambio entre la recepción y la factura (y céntimos de conversión).
        var difference = jl.Sum(x => x.Debit) - jl.Sum(x => x.Credit);
        if (difference > 0) jl.Add(new(await books.ExchangeAccountAsync(c, true, ct), 0, difference, $"Diferencia de cambio {number}"));
        else if (difference < 0) jl.Add(new(await books.ExchangeAccountAsync(c, false, ct), -difference, 0, $"Diferencia de cambio {number}"));
        var je = await journal.PostAsync(c, tx, new(posting, $"Compra {number} — {h.PartnerName}", "purchasing.invoice", number, jl,
            JournalDocument.For(h.PartnerDocType, h.PartnerDocNumber, r.DocTypeCode, number, r.IssueDate, due)), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        decimal detraction = 0;
        if (!string.IsNullOrWhiteSpace(r.DetractionCode))
        {
            var spot = await Detractions.ComputeAsync(pars, c, r.DetractionCode, total, r.IssueDate, ct, r.ReferenceValue ?? 0m);
            if (spot.Error is not null) return Problem(409, spot.Error);
            detraction = spot.Amount;
        }

        var id = Guid.NewGuid();
        await using (var ins = new NpgsqlCommand("""
            insert into purchasing.invoices(id, order_id, partner_id, partner_name, partner_doc_number, doc_type_code, series, doc_number, issue_date, due_date, posting_date,
                                            taxable, exempt, unaffected, igv, total, journal_entry_id, journal_number, created_by, detraction_code, detraction_amount, advance_total, currency_code, exchange_rate)
            values (@id, @o, @p, @pn, @pdn, @t, @s, @num, @d, @due, @post, @tx, @ex, @un, @igv, @tot, @je, @jn, @by, @dc, @da, @adv, @cur, @xr)
            """, c, tx))
        {
            ins.Parameters.AddWithValue("adv", applied.Sum(a => a.Total)); ins.Parameters.AddWithValue("cur", h.Currency); ins.Parameters.AddWithValue("xr", exchange);
            ins.Parameters.AddWithValue("dc", detraction > 0 ? r.DetractionCode! : DBNull.Value); ins.Parameters.AddWithValue("da", detraction);
            ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("o", orderId); ins.Parameters.AddWithValue("p", h.PartnerId); ins.Parameters.AddWithValue("pn", h.PartnerName);
            ins.Parameters.AddWithValue("pdn", (object?)h.PartnerDocNumber ?? DBNull.Value); ins.Parameters.AddWithValue("t", r.DocTypeCode); ins.Parameters.AddWithValue("s", series);
            ins.Parameters.AddWithValue("num", long.Parse(docNumber)); ins.Parameters.AddWithValue("d", r.IssueDate); ins.Parameters.AddWithValue("due", due); ins.Parameters.AddWithValue("post", posting);
            ins.Parameters.AddWithValue("tx", taxable); ins.Parameters.AddWithValue("ex", exempt); ins.Parameters.AddWithValue("un", unaffected); ins.Parameters.AddWithValue("igv", igv);
            ins.Parameters.AddWithValue("tot", total); ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number);
            ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        foreach (var (l, k) in lines.Select((l, k) => (l, k)))
        {
            await using var il = new NpgsqlCommand("insert into purchasing.invoice_lines(invoice_id, line_no, item_code, description, quantity, net_amount, affectation, local_cleared) values (@i, @n, @c, @d, @q, @a, @f, @lc)", c, tx);
            il.Parameters.AddWithValue("lc", cleared[k]);
            il.Parameters.AddWithValue("i", id); il.Parameters.AddWithValue("n", l.Line.LineNo); il.Parameters.AddWithValue("c", l.Line.ItemCode); il.Parameters.AddWithValue("d", l.Line.Description);
            il.Parameters.AddWithValue("q", l.Quantity); il.Parameters.AddWithValue("a", l.Net); il.Parameters.AddWithValue("f", l.Line.Aff);
            await il.ExecuteNonQueryAsync(ct);
        }
        foreach (var a in applied)
        {
            await using var ap = new NpgsqlCommand("insert into purchasing.advance_applications(invoice_id, advance_invoice_id) values (@i, @a)", c, tx);
            ap.Parameters.AddWithValue("i", id); ap.Parameters.AddWithValue("a", a.Id);
            await ap.ExecuteNonQueryAsync(ct);
        }
        await openItems.AddAsync(c, tx, new(id, OpenItemKinds.Payable, h.PartnerId, h.PartnerName, r.DocTypeCode, number, r.IssueDate, due, total, payable, h.PartnerDocType, h.PartnerDocNumber, DetractionAmount: detraction, Currency: h.Currency, Rate: exchange), ct);
        await Store.RefreshStatusAsync(c, tx, h, ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.bill", "purchase_invoice", id.ToString(), new { number, order = h.Number, total, journal = je.Entry.Number }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/purchasing/invoices/{id}", await Store.InvoiceDtoAsync(c, id, ct));
    }

    private static async Task<IResult> ReverseReceipt(Guid id, ReversePurchaseRequest r, HttpContext ctx, NpgsqlConnection c, IInventoryPosting inventory, IJournalPosting journal, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var reason = r.Reason?.Trim() ?? "";
        if (reason.Length is < 3 or > 200) return Problem(400, "Indique el motivo de la reversa (3 a 200 caracteres).");

        await using var tx = await c.BeginTransactionAsync(ct);
        Guid orderId, movement, entry; string number; bool reversed;
        await using (var q = new NpgsqlCommand("select order_id, inventory_movement_id, journal_entry_id, number, reversed_at is not null from purchasing.receipts where id = @id for update", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Results.NotFound();
            orderId = rd.GetGuid(0); movement = rd.GetGuid(1); entry = rd.GetGuid(2); number = rd.GetString(3); reversed = rd.GetBoolean(4);
        }
        var h = (await Store.OrderAsync(c, tx, orderId, true, ct))!;
        if (reversed) return Problem(409, "La recepción ya está revertida.");
        if (await FromImportAsync(c, tx, "receipt_id", id, ct)) return Problem(409, "La recepción es de una importación: anule la importación.");

        // El flete ya está dentro del valor del stock de esta recepción.
        await using (var q = new NpgsqlCommand("""
            select exists(select 1 from purchasing.freight_allocations a join purchasing.expenses e on e.id = a.expense_id where a.receipt_id = @id and e.reversed_at is null)
            """, c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "La recepción tiene flete cargado a su costo: anule primero ese gasto.");
        }

        // Lo facturado no puede quedar sin su recepción.
        await using (var q = new NpgsqlCommand("select line_no, quantity from purchasing.receipt_lines where receipt_id = @id", c, tx))
        {
            var lines = await Store.LinesAsync(c, tx, orderId, ct);
            q.Parameters.AddWithValue("id", id);
            await using var rd = await q.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
            {
                var line = lines.Single(l => l.LineNo == rd.GetInt32(0));
                if (line.Received - rd.GetDecimal(1) < line.Billed) return Problem(409, $"La línea {line.LineNo} ya está facturada: anule primero la factura.");
            }
        }

        var today = PeruTime.Today;
        var text = $"Reversa de {number}: {reason}";
        var mv = await inventory.ReverseAsync(c, tx, movement, today, text, CurrentUser.Id(ctx), ct);
        if (!mv.Ok) return Problem(409, $"Inventario: {mv.Error}");
        var je = await journal.ReverseAsync(c, tx, entry, today, text, CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        await using (var up = new NpgsqlCommand("update purchasing.receipts set reversed_at = now(), reversal_reason = @r where id = @id", c, tx))
        { up.Parameters.AddWithValue("id", id); up.Parameters.AddWithValue("r", reason); await up.ExecuteNonQueryAsync(ct); }
        if (h.Status != PurchaseStatuses.Cancelled) await Store.RefreshStatusAsync(c, tx, h, ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.reverse_receipt", "purchase_receipt", id.ToString(), new { number, reason }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await Store.OrderDtoAsync(c, orderId, ct));
    }

    private static async Task<IResult> ReverseInvoice(Guid id, ReversePurchaseRequest r, HttpContext ctx, NpgsqlConnection c, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var reason = r.Reason?.Trim() ?? "";
        if (reason.Length is < 3 or > 200) return Problem(400, "Indique el motivo de la anulación (3 a 200 caracteres).");

        await using var tx = await c.BeginTransactionAsync(ct);
        Guid orderId, entry; string number; bool reversed;
        await using (var q = new NpgsqlCommand("select order_id, journal_entry_id, series || '-' || doc_number, reversed_at is not null from purchasing.invoices where id = @id", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Results.NotFound();
            orderId = rd.GetGuid(0); entry = rd.GetGuid(1); number = rd.GetString(2); reversed = rd.GetBoolean(3);
        }
        var h = (await Store.OrderAsync(c, tx, orderId, true, ct))!;
        if (reversed) return Problem(409, "La factura ya está anulada.");
        if (await FromImportAsync(c, tx, "invoice_id", id, ct)) return Problem(409, "La factura es de una importación: anule la importación.");
        if (await openItems.AppliedAsync(c, tx, id, ct) != 0) return Problem(409, "La factura tiene pagos aplicados: anule primero los pagos.");
        await using (var q = new NpgsqlCommand("select exists(select 1 from purchasing.advance_applications a join purchasing.invoices f on f.id = a.invoice_id where a.advance_invoice_id = @id and f.reversed_at is null)", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "El anticipo ya está descontado en una factura: anule primero esa factura.");
        }
        await using (var q = new NpgsqlCommand("select exists(select 1 from purchasing.notes where invoice_id = @id and reversed_at is null)", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "La factura tiene notas vigentes: anúlelas primero.");
        }

        var je = await journal.ReverseAsync(c, tx, entry, PeruTime.Today, $"Anulación de {number}: {reason}", CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        await using (var up = new NpgsqlCommand("update purchasing.invoices set reversed_at = now(), reversal_reason = @r where id = @id", c, tx))
        { up.Parameters.AddWithValue("id", id); up.Parameters.AddWithValue("r", reason); await up.ExecuteNonQueryAsync(ct); }
        await openItems.CancelAsync(c, tx, id, ct);
        if (h.Status != PurchaseStatuses.Cancelled) await Store.RefreshStatusAsync(c, tx, h, ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.reverse_invoice", "purchase_invoice", id.ToString(), new { number, reason }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await Store.InvoiceDtoAsync(c, id, ct));
    }
}
