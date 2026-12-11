using NovaERP.BuildingBlocks.Persistence;
using NovaERP.Modules.Treasury.Contracts;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Approvals.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.BuildingBlocks;

namespace NovaERP.Modules.Sales;

internal static partial class Endpoints
{
    private const string ApprovalDocType = "sales.order";
    private static IResult Problem(int status, string m) => Results.Problem(m, statusCode: status);
    private static DateOnly Today => PeruTime.Today;

    [GeneratedRegex("^[FB][A-Z0-9]{3}$")] private static partial Regex InvoiceSeries();

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/sales");
        MapNotes(g);
        MapAdvances(g);
        MapVoiding(g);
        MapReissue(g);

        g.MapGet("/orders", (HttpContext ctx, ITenantDatabase db, string? docType, string? status) =>
            db.RunAsync(ctx, async c => Results.Ok(await Store.ListAsync(c, ctx.Response, ListPage.From(ctx.Request), docType, status, ctx.RequestAborted)))).RequireAuthorization(SalesPermissions.Read);
        g.MapGet("/orders/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => await Store.DetailAsync(c, null, id, ctx.RequestAborted) is { } d ? Results.Ok(d) : Results.NotFound())).RequireAuthorization(SalesPermissions.Read);

        g.MapPost("/orders", (SaveOrderRequest r, HttpContext ctx, ITenantDatabase db, IPartnerLookup partners, IItemLookup items, IParameters pars, INumberSeries numbering, IAuditWriter audit) =>
            db.RunAsync(ctx, c => Save(null, r, ctx, c, partners, items, pars, numbering, audit))).RequireAuthorization(SalesPermissions.Manage);
        g.MapPut("/orders/{id:guid}", (Guid id, SaveOrderRequest r, HttpContext ctx, ITenantDatabase db, IPartnerLookup partners, IItemLookup items, IParameters pars, INumberSeries numbering, IAuditWriter audit, IApprovalGate gate) =>
            db.RunAsync(ctx, c => Save(id, r, ctx, c, partners, items, pars, numbering, audit, gate))).RequireAuthorization(SalesPermissions.Manage);

        g.MapPost("/orders/{id:guid}/cancel", (Guid id, HttpContext ctx, ITenantDatabase db, IApprovalGate gate, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var h = await Store.HeaderAsync(c, tx, id, true, ct);
                if (h is null) return Results.NotFound();
                if (h.Status is OrderStatuses.Invoiced or OrderStatuses.Cancelled or OrderStatuses.Converted) return Problem(409, "El documento ya no puede cancelarse.");
                if ((await Advances.LiveAsync(c, tx, id, ct)).Count > 0) return Problem(409, "El pedido tiene anticipos vigentes: anúlelos o devuélvalos con nota de crédito antes de cancelarlo.");
                await gate.CancelPendingAsync(c, tx, ApprovalDocType, id, ct);
                await Store.SetStatusAsync(c, tx, id, OrderStatuses.Cancelled, null, false, ct);
                await audit.WriteAsync(c, tx, ctx, "sales.cancel", "sales_order", id.ToString(), new { h.Number, from = h.Status }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.DetailAsync(c, null, id, ct));
            })).RequireAuthorization(SalesPermissions.Manage);

        // Cotización → pedido (borrador). La cotización queda "converted".
        g.MapPost("/orders/{id:guid}/convert", (Guid id, HttpContext ctx, ITenantDatabase db, IPartnerLookup partners, IItemLookup items, IParameters pars, INumberSeries numbering, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var q = await Store.HeaderAsync(c, tx, id, true, ct);
                if (q is null) return Results.NotFound();
                if (q.DocType != SalesDocTypes.Quotation) return Problem(409, "Solo las cotizaciones se convierten en pedido.");
                if (q.Status != OrderStatuses.Draft) return Problem(409, "Solo se convierten cotizaciones vigentes (en borrador).");
                if (q.ValidUntil is { } v && v < Today) return Problem(409, "La cotización está vencida.");
                var lines = await Store.LinesAsync(c, tx, id, ct);
                var req = new SaveOrderRequest(SalesDocTypes.Order, q.PartnerId, Today, null, q.Notes, lines.Select(l => new OrderLineInput(l.ItemId, l.WarehouseId, l.Qty, l.Price, l.Disc)).ToList(), q.Currency);
                var built = await Build(req, c, partners, items, pars, ct);
                if (built.Error is not null) return Problem(409, built.Error);
                await numbering.EnsureAsync(c, tx, "sales.order", "PE", ct);
                var number = (await numbering.NextAsync(c, tx, "sales.order", "PE", ct)).Formatted;
                var newId = Guid.NewGuid();
                var h = built.Header! with { Id = newId, Number = number, DocType = SalesDocTypes.Order, QuotationId = id, CreatedBy = CurrentUser.Id(ctx), Status = OrderStatuses.Draft };
                await Store.InsertHeaderAsync(c, tx, h, ct);
                await Store.ReplaceLinesAsync(c, tx, newId, built.Lines!, ct);
                await Store.SetStatusAsync(c, tx, id, OrderStatuses.Converted, null, false, ct);
                await audit.WriteAsync(c, tx, ctx, "sales.convert", "sales_order", newId.ToString(), new { quotation = q.Number, order = number }, ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/sales/orders/{newId}", await Store.DetailAsync(c, null, newId, ct));
            })).RequireAuthorization(SalesPermissions.Manage);

        // Confirmar pedido: pasa por el motor de aprobaciones. Si queda pendiente, se vuelve a llamar tras la decisión.
        g.MapPost("/orders/{id:guid}/confirm", (Guid id, HttpContext ctx, ITenantDatabase db, IApprovalGate gate, IAuditWriter audit, IExchangeRates rates) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var h = await Store.HeaderAsync(c, tx, id, true, ct);
                if (h is null) return Results.NotFound();
                if (h.DocType != SalesDocTypes.Order) return Problem(409, "Solo se confirman pedidos; convierta la cotización primero.");
                if (h.Status is not (OrderStatuses.Draft or OrderStatuses.PendingApproval)) return Problem(409, $"Un pedido en estado '{h.Status}' no puede confirmarse.");
                var lines = await Store.LinesAsync(c, tx, id, ct);
                // Los límites de aprobación están en soles.
                var (rate, noRate) = await RateAsync(c, rates, h.Currency, Today, ct);
                if (noRate is not null) return Problem(409, noRate);
                var facts = new Dictionary<string, decimal> { [ApprovalFacts.Amount] = ForeignCurrencies.ToLocal(h.Totals.Total, rate), [ApprovalFacts.DiscountPct] = lines.Max(l => l.Disc) };
                var snapshot = JsonSerializer.Serialize(new { h.Number, h.PartnerName, h.Totals.Total, lines = lines.Select(l => new { l.ItemCode, l.Qty, l.Price, l.Disc }) });
                var outcome = await gate.EvaluateAsync(c, tx, new(ApprovalDocType, id, h.Number, CurrentUser.Id(ctx), CurrentUser.Username(ctx), facts, snapshot), ct);
                var confirmed = outcome.State is ApprovalStates.NotRequired or ApprovalStates.Approved;
                await Store.SetStatusAsync(c, tx, id, confirmed ? OrderStatuses.Confirmed : OrderStatuses.PendingApproval, confirmed ? null : outcome.RequestId, confirmed, ct);
                await audit.WriteAsync(c, tx, ctx, "sales.confirm", "sales_order", id.ToString(), new { h.Number, outcome = outcome.State }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.DetailAsync(c, null, id, ct));
            })).RequireAuthorization(SalesPermissions.Confirm);

        g.MapPost("/orders/{id:guid}/invoice", (Guid id, InvoiceRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, INumberSeries numbering, IInventoryPosting inventory, IJournalPosting journal, IAuditWriter audit, IElectronicInvoicing einv, IPartnerLookup partners, IOpenItems openItems, ITaxRegistry registry, IAccountingBooks books, IExchangeRates rates) =>
            db.RunAsync(ctx, c => Invoice(id, r, ctx, c, pars, numbering, inventory, journal, audit, einv, partners, openItems, registry, books, rates))).RequireAuthorization(SalesPermissions.Invoice);

        g.MapGet("/summary", (HttpContext ctx, ITenantDatabase db, int? months) =>
            db.RunAsync(ctx, async c => Results.Ok(await Store.SummaryAsync(c, Today, Math.Clamp(months ?? 6, 1, 24), ctx.RequestAborted)))).RequireAuthorization(SalesPermissions.Read);

        g.MapGet("/invoices", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(await Store.InvoicesAsync(c, ctx.Response, ListPage.From(ctx.Request), ctx.RequestAborted)))).RequireAuthorization(SalesPermissions.Read);
        g.MapGet("/invoices/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db, IElectronicInvoicing einv) =>
            db.RunAsync(ctx, async c => await WithElectronic(c, einv, id, ctx.RequestAborted) is { } d ? Results.Ok(d) : Results.NotFound())).RequireAuthorization(SalesPermissions.Read);

        // ---------- configuración (tasa de IGV y cuentas) ----------
        g.MapGet("/setup", (HttpContext ctx, ITenantDatabase db, IParameters pars, IAccountingBooks books) =>
            db.RunAsync(ctx, async c => Results.Ok(await SetupStatusAsync(c, pars, books, ctx.RequestAborted)))).RequireAuthorization(SalesPermissions.Read);
        g.MapPost("/setup/apply-defaults", (HttpContext ctx, ITenantDatabase db, IParameters pars, IAccountingBooks books, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var igvAccount = await books.ResolveAsync(c, IgvAccounts.Own, ct);
                await using var tx = await c.BeginTransactionAsync(ct);
                var added = new List<string>();
                foreach (var (key, (value, source)) in SalesParameters.Defaults)
                    if (await pars.GetAsync(c, key, Today, ct) is null && await pars.AddAsync(c, tx, key, new DateOnly(2000, 1, 1), key == SalesParameters.Igv ? igvAccount : await books.DetailAsync(c, value, ct), source, CurrentUser.Id(ctx), ct)) added.Add(key);
                await audit.WriteAsync(c, tx, ctx, "sales.setup", "sales_setup", "defaults", new { added }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await SetupStatusAsync(c, pars, books, ct));
            })).RequireAuthorization(SalesPermissions.Setup);
    }

    private static async Task<SetupStatus> SetupStatusAsync(NpgsqlConnection c, IParameters pars, IAccountingBooks books, CancellationToken ct)
    {
        var igvAccount = await books.ResolveAsync(c, IgvAccounts.Own, ct);
        var items = new List<SetupItem>();
        foreach (var (key, (value, source)) in SalesParameters.Defaults)
            items.Add(new(key, (await pars.GetAsync(c, key, Today, ct))?.Value, key == SalesParameters.Igv ? igvAccount : await books.DetailAsync(c, value, ct), source));
        return new(items.All(i => i.CurrentValue is not null), items);
    }

    // ---------- armado y validación de un documento ----------
    private sealed record Built(HeaderRow? Header, IReadOnlyList<LineRow>? Lines, string? Error);

    private static async Task<Built> Build(SaveOrderRequest r, NpgsqlConnection c, IPartnerLookup partners, IItemLookup items, IParameters pars, CancellationToken ct)
    {
        if (OrderRules.Validate(r, false) is { } why) return new(null, null, why);
        var p = await partners.GetAsync(c, r.PartnerId, ct);
        if (p is null || !p.IsActive || !p.IsCustomer) return new(null, null, "El cliente no existe, está inactivo o no está marcado como cliente.");
        var rate = await pars.GetAsync(c, SalesParameters.IgvRate, r.IssueDate, ct);
        if (rate is null || !decimal.TryParse(rate.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var igvRate) || igvRate is < 0 or > 1)
            return new(null, null, "Falta configurar la tasa del IGV (parámetro tax.igv_rate). Use la configuración de ventas.");
        var found = await items.FindAsync(c, r.Lines.Select(l => l.ItemId), ct);
        var rows = new List<LineRow>();
        var currency = r.CurrencyCode ?? ForeignCurrencies.Local;
        if (currency is not ("PEN" or "USD" or "EUR")) return new(null, null, "Moneda no admitida (PEN, USD o EUR).");
        for (var i = 0; i < r.Lines.Count; i++)
        {
            var l = r.Lines[i]; var n = i + 1;
            if (!found.TryGetValue(l.ItemId, out var it) || !it.IsActive) return new(null, null, $"Línea {n}: el artículo no existe o está inactivo.");
            if (!it.IsSold) return new(null, null, $"Línea {n}: el artículo {it.Code} no está marcado para venta.");
            if (it.Kind == "inventory" && l.WarehouseId is null) return new(null, null, $"Línea {n}: indique el almacén de salida para el artículo {it.Code}.");
            // El precio de lista está en soles: en otra moneda hay que indicarlo.
            if (l.UnitPrice is null && currency != ForeignCurrencies.Local) return new(null, null, $"Línea {n}: indique el precio en {currency}.");
            var price = l.UnitPrice ?? it.ListPrice;
            var net = SalesCalculator.LineNet(new(l.Quantity, price, l.DiscountPct, it.TaxAffectation));
            rows.Add(new(n, it.Id, it.Code, it.Name, it.UomCode, it.Kind == "inventory" ? l.WarehouseId : null, it.Kind, l.Quantity, price, l.DiscountPct, it.TaxAffectation, net));
        }
        var totals = SalesCalculator.Compute(rows.Select(x => new CalcLine(x.Qty, x.Price, x.Disc, x.Aff)).ToList(), igvRate);
        if (totals.Total <= 0) return new(null, null, "El total del documento debe ser mayor que cero.");
        var header = new HeaderRow(Guid.Empty, "", r.DocType ?? SalesDocTypes.Order, OrderStatuses.Draft, p.Id, p.Name, p.DocType, p.DocNumber, r.IssueDate, r.ValidUntil, r.Notes?.Trim(), null, totals, igvRate, null, null, currency);
        return new(header, rows, null);
    }

    private static async Task<IResult> Save(Guid? id, SaveOrderRequest r, HttpContext ctx, NpgsqlConnection c, IPartnerLookup partners, IItemLookup items, IParameters pars,
        INumberSeries numbering, IAuditWriter audit, IApprovalGate? gate = null)
    {
        var ct = ctx.RequestAborted;
        if (OrderRules.Validate(r, id is null) is { } why) return Problem(400, why);
        var built = await Build(r, c, partners, items, pars, ct);
        if (built.Error is not null) return Problem(400, built.Error);

        await using var tx = await c.BeginTransactionAsync(ct);
        if (id is null)
        {
            var (type, code) = r.DocType == SalesDocTypes.Quotation ? ("sales.quotation", "CT") : ("sales.order", "PE");
            await numbering.EnsureAsync(c, tx, type, code, ct);
            var number = (await numbering.NextAsync(c, tx, type, code, ct)).Formatted;
            var nid = Guid.NewGuid();
            await Store.InsertHeaderAsync(c, tx, built.Header! with { Id = nid, Number = number, DocType = r.DocType!, CreatedBy = CurrentUser.Id(ctx) }, ct);
            await Store.ReplaceLinesAsync(c, tx, nid, built.Lines!, ct);
            await audit.WriteAsync(c, tx, ctx, "sales.create", "sales_order", nid.ToString(), new { number, r.DocType, total = built.Header!.Totals.Total }, ct);
            await tx.CommitAsync(ct);
            return Results.Created($"/api/sales/orders/{nid}", await Store.DetailAsync(c, null, nid, ct));
        }
        var cur = await Store.HeaderAsync(c, tx, id.Value, true, ct);
        if (cur is null) return Results.NotFound();
        if (cur.Status is not (OrderStatuses.Draft or OrderStatuses.PendingApproval)) return Problem(409, $"Un documento en estado '{cur.Status}' no se edita.");
        if (gate is not null) await gate.CancelPendingAsync(c, tx, ApprovalDocType, id.Value, ct);   // editar reinicia el proceso de aprobación
        await Store.UpdateHeaderAsync(c, tx, built.Header! with { Id = id.Value, Status = OrderStatuses.Draft }, ct);
        await Store.ReplaceLinesAsync(c, tx, id.Value, built.Lines!, ct);
        await audit.WriteAsync(c, tx, ctx, "sales.update", "sales_order", id.Value.ToString(), new { cur.Number, total = built.Header!.Totals.Total }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await Store.DetailAsync(c, null, id.Value, ct));
    }

    // ---------- facturación: salida de stock + costo de ventas + asiento + comprobante, todo en una transacción ----------
    private static async Task<IResult> Invoice(Guid id, InvoiceRequest r, HttpContext ctx, NpgsqlConnection c, IParameters pars, INumberSeries numbering,
        IInventoryPosting inventory, IJournalPosting journal, IAuditWriter audit, IElectronicInvoicing einv, IPartnerLookup partners, IOpenItems openItems, ITaxRegistry registry, IAccountingBooks books, IExchangeRates rates)
    {
        var ct = ctx.RequestAborted;
        if (r.SeriesCode is null || !InvoiceSeries().IsMatch(r.SeriesCode)) return Problem(400, "Serie inválida: F más tres letras o dígitos para facturas (p. ej. F001), B para boletas (p. ej. B001).");
        var isBoleta = r.SeriesCode[0] == 'B';
        var docCode = isBoleta ? Sunat.BoletaCode : Sunat.InvoiceCode;
        var docName = isBoleta ? "Boleta" : "Factura";
        var issue = r.IssueDate ?? Today;
        if (issue > Today) return Problem(400, "La fecha de emisión no puede ser futura.");

        await using var tx = await c.BeginTransactionAsync(ct);
        var h = await Store.HeaderAsync(c, tx, id, true, ct);
        if (h is null) return Results.NotFound();
        if (h.DocType != SalesDocTypes.Order || h.Status != OrderStatuses.Confirmed) return Problem(409, "Solo se factura un pedido confirmado (y aprobado, si lo requería).");
        if (issue < h.IssueDate) return Problem(400, "La factura no puede tener fecha anterior al pedido.");
        // Sin vencimiento explícito se aplica el plazo de pago del cliente.
        var due = r.DueDate ?? issue.AddDays((await partners.GetAsync(c, h.PartnerId, ct))?.PaymentTermsDays ?? 0);
        if (due < issue) return Problem(400, "El vencimiento no puede ser anterior a la emisión.");
        // IGV: tipo de cambio venta publicado por la SBS a la fecha de emisión.
        var (exchange, missingRate) = await RateAsync(c, rates, h.Currency, issue, ct);
        if (missingRate is not null) return Problem(409, missingRate);
        var foreign = h.Currency != ForeignCurrencies.Local;
        if (foreign && (!string.IsNullOrWhiteSpace(r.DetractionCode) || !string.IsNullOrWhiteSpace(r.PerceptionRegime)))
            return Problem(409, "La detracción y la percepción en moneda extranjera aún no se soportan.");
        if (await CheckBuyerAsync(c, pars, isBoleta, h.PartnerDocType, h.PartnerDocNumber, ForeignCurrencies.ToLocal(h.Totals.Total, exchange), issue, ct) is { } buyer) return Problem(409, buyer);
        if (!await einv.IssuerConfiguredAsync(c, ct)) return Problem(409, "Faltan los datos del emisor (RUC y razón social) de facturación electrónica. Configúrelos antes de facturar.");

        string? Acc(ParameterValue? p) => p?.Value;
        var receivable = Acc(await pars.GetAsync(c, SalesParameters.Receivable, issue, ct));
        var revGoods = Acc(await pars.GetAsync(c, SalesParameters.RevenueGoods, issue, ct));
        var revServ = Acc(await pars.GetAsync(c, SalesParameters.RevenueServices, issue, ct));
        var igvAcc = Acc(await pars.GetAsync(c, SalesParameters.Igv, issue, ct));
        var cogsAcc = Acc(await pars.GetAsync(c, SalesParameters.Cogs, issue, ct));
        var invAcc = Acc(await pars.GetAsync(c, SalesParameters.Inventory, issue, ct));
        if (new[] { receivable, revGoods, revServ, igvAcc, cogsAcc, invAcc }.Any(x => x is null)) return Problem(409, "Faltan cuentas contables de ventas. Complete la configuración de ventas.");

        var lines = await Store.LinesAsync(c, tx, id, ct);
        DetractionData? detraction = null;
        if (!string.IsNullOrWhiteSpace(r.DetractionCode))
        {
            if (isBoleta) return Problem(409, "La detracción se declara en facturas, no en boletas.");
            if (Detractions.CheckDetails(Detractions.Find(r.DetractionCode), r.Fishing, r.Cargo, lines.Count) is { } missing) return Problem(409, missing);
            var spot = await Detractions.ComputeAsync(pars, c, r.DetractionCode, h.Totals.Total, issue, ct, r.Cargo?.ServiceReferenceValue ?? 0m);
            if (spot.Error is not null) return Problem(409, spot.Error);
            detraction = new(r.DetractionCode, spot.Percent, spot.Amount, Fishing: r.Fishing, Cargo: r.Cargo);
        }

        PerceptionData? perception = null;
        if (!string.IsNullOrWhiteSpace(r.PerceptionRegime))
        {
            if (PerceptionRegimes.Find(r.PerceptionRegime) is not { } regime) return Problem(400, "Régimen de percepción desconocido.");
            if (due != issue) return Problem(409, "La percepción en el comprobante solo aplica a ventas al contado (vencimiento igual a la emisión). Al crédito se emite el comprobante de percepción al cobrar.");
            if (detraction is not null) return Problem(409, "Una operación con detracción no lleva percepción.");
            if (!await pars.IsAsync(c, TaxAgentParameters.PerceptionAgent, issue, ct)) return Problem(409, $"La empresa no está registrada como agente de percepción (parámetro {TaxAgentParameters.PerceptionAgent}).");
            var listed = await registry.KindsAsync(c, h.PartnerDocNumber, issue, ct);
            if (listed.Contains(TaxRegistryKinds.RetentionAgent) || listed.Contains(TaxRegistryKinds.PerceptionExempt))
                return Problem(409, "El cliente está excluido de la percepción según los padrones cargados.");
            perception = new(regime.Code, regime.ChargeCode, regime.Rate, h.Totals.Total, decimal.Round(h.Totals.Total * regime.Rate, 2, MidpointRounding.AwayFromZero));
        }
        // Anticipos del pedido: la factura final los descuenta todos (importes, IGV y saldo quedan netos).
        var advances = await Advances.LiveAsync(c, tx, id, ct);
        if (advances.Count > 0)
        {
            if (detraction is not null || perception is not null) return Problem(409, "Una factura con anticipos no admite todavía detracción ni percepción.");
            if (issue < advances.Max(x => x.IssueDate)) return Problem(400, "La factura final no puede tener fecha anterior a sus anticipos.");
            foreach (var adv in advances)
            {
                var state = await einv.GetAsync(c, adv.Id, ct);
                if (state?.Status != EDocStatuses.Accepted || state.VoidPending)
                    return Problem(409, $"El anticipo {adv.Number} aún no está aceptado o tiene una baja en curso" + (adv.DocTypeCode == Sunat.BoletaCode ? " (informe la boleta en el resumen diario)." : "."));
            }
        }
        decimal Advanced(string aff) => advances.Where(x => x.Affectation == aff).Sum(x => x.Base);
        var net = h.Totals with
        {
            Taxable = h.Totals.Taxable - Advanced(TaxAff.Taxed), Exempt = h.Totals.Exempt - Advanced(TaxAff.Exempt), Unaffected = h.Totals.Unaffected - Advanced(TaxAff.Unaffected),
            Igv = h.Totals.Igv - advances.Sum(x => x.Igv), Total = h.Totals.Total - advances.Sum(x => x.Total),
        };
        var advanceBase = advances.Sum(x => x.Base);
        var advanceAcc = advances.Count == 0 ? null : await AdvanceAccountAsync(c, pars, issue, ct);
        var perceived = perception?.Amount ?? 0m;
        var perceptionAcc = perception is null ? null
            : Acc(await pars.GetAsync(c, "tax.account.perception", issue, ct)) ?? await books.ResolveAsync(c, IgvAccounts.Perception, ct);

        var invoiceId = Guid.NewGuid();

        // 1) salida de inventario (costo de ventas)
        var costByLine = new Dictionary<int, decimal>();
        string? movNumber = null; Guid? movId = null;
        var stockLines = lines.Where(l => l.Kind == "inventory").ToList();
        if (stockLines.Count > 0)
        {
            var draft = new MovementDraft("issue", issue, $"Venta {h.Number}", "sales.invoice", h.Number,
                stockLines.Select(l => new MovementLineDraft(l.ItemId, l.WarehouseId!.Value, l.Qty)).ToList());
            var mv = await inventory.PostAsync(c, tx, draft, CurrentUser.Id(ctx), ct);
            if (!mv.Ok) return Problem(409, $"Inventario: {mv.Error}");
            movNumber = mv.Movement!.Number; movId = mv.Movement.Id;
            for (var i = 0; i < stockLines.Count; i++) costByLine[stockLines[i].LineNo] = Math.Abs(mv.Movement.Lines[i].ValueDelta);
        }
        var cost = costByLine.Values.Sum();

        // 2) número del comprobante (gapless dentro de esta transacción)
        await numbering.EnsureAsync(c, tx, "sales.invoice", r.SeriesCode, ct);
        var issued = await numbering.NextAsync(c, tx, "sales.invoice", r.SeriesCode, ct);
        var number = issued.Formatted;

        // 3) asiento contable
        var revenueGoods = lines.Where(l => l.Kind != "service").Sum(l => l.Net);
        var revenueServices = lines.Where(l => l.Kind == "service").Sum(l => l.Net);
        var jl = new List<JournalLineDraft> { new(receivable!, net.Total + perceived, 0, $"{docName} {number}") };
        if (advanceBase > 0) jl.Add(new(advanceAcc!, advanceBase, 0, $"Aplica anticipos {number}"));
        if (perceived > 0) jl.Add(new(perceptionAcc!, 0, perceived, $"Percepción IGV {number}"));
        if (revenueGoods > 0) jl.Add(new(revGoods!, 0, revenueGoods, $"Ventas de bienes {number}"));
        if (revenueServices > 0) jl.Add(new(revServ!, 0, revenueServices, $"Ventas de servicios {number}"));
        if (net.Igv > 0) jl.Add(new(igvAcc!, 0, net.Igv, $"IGV {number}"));
        jl = ForeignCurrencies.ToLocal(jl, h.Currency, exchange, 1);                      // el costo ya está en soles
        if (cost > 0) { jl.Add(new(cogsAcc!, cost, 0, $"Costo de ventas {number}")); jl.Add(new(invAcc!, 0, cost, $"Salida de existencias {number}")); }
        var je = await journal.PostAsync(c, tx, new(issue, $"{docName} {number} — {h.PartnerName}", "sales.invoice", number, jl,
            JournalDocument.For(h.PartnerDocType, h.PartnerDocNumber, docCode, number, issue, due)), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        // 4) comprobante
        await using (var ins = new NpgsqlCommand("""
            insert into sales.invoices(id, number, order_id, partner_id, partner_name, partner_doc_type, partner_doc_number, issue_date, due_date, taxable, exempt, unaffected, igv, total,
                                       cost_of_sales, journal_entry_id, journal_number, inventory_movement_id, inventory_number, created_by, doc_type_code, detraction_code, detraction_percent, detraction_amount, detraction_details, perception_regime, perception_rate, perception_amount, advance_total, currency_code, exchange_rate)
            values (@id, @num, @o, @p, @pn, @pdt, @pdn, @d, @due, @tx, @ex, @un, @igv, @tot, @cost, @je, @jn, @mv, @mn, @by, @dtc, @dc, @dp, @da, @dd, @pr, @prt, @pra, @adv, @cur, @xr)
            """, c, tx))
        {
            ins.Parameters.AddWithValue("id", invoiceId); ins.Parameters.AddWithValue("num", number); ins.Parameters.AddWithValue("o", id); ins.Parameters.AddWithValue("p", h.PartnerId);
            ins.Parameters.AddWithValue("pn", h.PartnerName); ins.Parameters.AddWithValue("pdt", h.PartnerDocType); ins.Parameters.AddWithValue("pdn", (object?)h.PartnerDocNumber ?? DBNull.Value);
            ins.Parameters.AddWithValue("dc", (object?)detraction?.Code ?? DBNull.Value); ins.Parameters.AddWithValue("dp", (object?)detraction?.Percent ?? DBNull.Value); ins.Parameters.AddWithValue("da", detraction?.Amount ?? 0m);
            ins.Parameters.Add(new NpgsqlParameter("dd", NpgsqlTypes.NpgsqlDbType.Jsonb)
            {
                Value = detraction is { Fishing: not null } or { Cargo: not null } ? JsonSerializer.Serialize(detraction) : DBNull.Value,
            });
            ins.Parameters.AddWithValue("pr", (object?)perception?.Regime ?? DBNull.Value); ins.Parameters.AddWithValue("prt", (object?)perception?.Rate ?? DBNull.Value); ins.Parameters.AddWithValue("pra", perceived);
            ins.Parameters.AddWithValue("adv", advances.Sum(x => x.Total)); ins.Parameters.AddWithValue("cur", h.Currency); ins.Parameters.AddWithValue("xr", exchange);
            ins.Parameters.AddWithValue("d", issue); ins.Parameters.AddWithValue("due", due); ins.Parameters.AddWithValue("tx", net.Taxable); ins.Parameters.AddWithValue("ex", net.Exempt);
            ins.Parameters.AddWithValue("un", net.Unaffected); ins.Parameters.AddWithValue("igv", net.Igv); ins.Parameters.AddWithValue("tot", net.Total); ins.Parameters.AddWithValue("cost", cost);
            ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number); ins.Parameters.AddWithValue("mv", (object?)movId ?? DBNull.Value);
            ins.Parameters.AddWithValue("mn", (object?)movNumber ?? DBNull.Value); ins.Parameters.AddWithValue("dtc", docCode); ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        foreach (var l in lines)
        {
            await using var il = new NpgsqlCommand("insert into sales.invoice_lines(invoice_id, line_no, item_code, description, quantity, unit_price, discount_pct, affectation, net_amount, cost_value) values (@i, @n, @c, @d, @q, @p, @ds, @a, @net, @cv)", c, tx);
            il.Parameters.AddWithValue("i", invoiceId); il.Parameters.AddWithValue("n", l.LineNo); il.Parameters.AddWithValue("c", l.ItemCode); il.Parameters.AddWithValue("d", l.Description);
            il.Parameters.AddWithValue("q", l.Qty); il.Parameters.AddWithValue("p", l.Price); il.Parameters.AddWithValue("ds", l.Disc); il.Parameters.AddWithValue("a", l.Aff);
            il.Parameters.AddWithValue("net", l.Net); il.Parameters.AddWithValue("cv", costByLine.GetValueOrDefault(l.LineNo));
            await il.ExecuteNonQueryAsync(ct);
        }
        foreach (var adv in advances)
        {
            await using var ap = new NpgsqlCommand("insert into sales.advance_applications(invoice_id, advance_invoice_id, affectation, base_amount, igv, total) values (@i, @a, @af, @b, @g, @t)", c, tx);
            ap.Parameters.AddWithValue("i", invoiceId); ap.Parameters.AddWithValue("a", adv.Id); ap.Parameters.AddWithValue("af", adv.Affectation);
            ap.Parameters.AddWithValue("b", adv.Base); ap.Parameters.AddWithValue("g", adv.Igv); ap.Parameters.AddWithValue("t", adv.Total);
            await ap.ExecuteNonQueryAsync(ct);
        }
        // XML UBL del comprobante, en la misma transacción: si no se pudiera generar, no se emite la factura.
        var prep = await einv.PrepareAsync(c, tx, invoiceId, new(docCode, r.SeriesCode, issued.Number, issue, TimeOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)), due > issue ? due : null, h.Currency, perception is not null ? "2001" : Detractions.Find(detraction?.Code)?.OperationType ?? "0101",
            new(h.PartnerDocType, string.IsNullOrWhiteSpace(h.PartnerDocNumber) ? "-" : h.PartnerDocNumber, h.PartnerName), h.IgvRate, net.Taxable, net.Exempt, net.Unaffected, net.Igv, net.Total, due > issue,
            lines.Select(l => new EInvoiceLine(l.LineNo, l.ItemCode, l.Description, l.Uom, l.Qty, l.Price, l.Disc, l.Aff, l.Net)).ToList(), Detraction: detraction, Perception: perception, Prepaid: advances.Count == 0 ? null : await Advances.PrepaidAsync(c, tx, invoiceId, ct)), ct);
        if (!prep.Ok) return Problem(409, $"Facturación electrónica: {prep.Error}");
        await openItems.AddAsync(c, tx, new(invoiceId, OpenItemKinds.Receivable, h.PartnerId, h.PartnerName, docCode, number, issue, due, net.Total + perceived, receivable!, h.PartnerDocType, h.PartnerDocNumber, DetractionAmount: detraction?.Amount ?? 0m, PerceptionAmount: perceived, Currency: h.Currency, Rate: exchange), ct);
        await Store.SetStatusAsync(c, tx, id, OrderStatuses.Invoiced, h.ApprovalRequestId, false, ct);
        await audit.WriteAsync(c, tx, ctx, "sales.invoice", "sales_invoice", invoiceId.ToString(), new { number, order = h.Number, net.Total, cost, journal = je.Entry.Number, inventory = movNumber }, ct);
        await tx.CommitAsync(ct);
        // El envío al OSE ocurre después de confirmar: una falla del OSE no deshace la factura (queda pendiente y se reintenta).
        try { await einv.SendAsync(c, invoiceId, ct); } catch (Exception e) when (e is not OperationCanceledException) { /* el estado del comprobante ya refleja el error */ }
        return Results.Created($"/api/sales/invoices/{invoiceId}", await WithElectronic(c, einv, invoiceId, ct));
    }

    /// <summary>Tipo de cambio venta a la fecha; 1 en soles.</summary>
    private static async Task<(decimal Rate, string? Error)> RateAsync(NpgsqlConnection c, IExchangeRates rates, string currency, DateOnly date, CancellationToken ct)
    {
        if (currency == ForeignCurrencies.Local) return (1m, null);
        var rate = await rates.OnAsync(c, currency, date, ct);
        return rate is null ? (0m, $"Registre el tipo de cambio de {currency} al {date:dd/MM/yyyy} (o anterior).") : (rate.Sell, null);
    }

    private static async Task<InvoiceDto?> WithElectronic(NpgsqlConnection c, IElectronicInvoicing einv, Guid id, CancellationToken ct)
    {
        var dto = await Store.InvoiceAsync(c, id, ct);
        if (dto is null) return null;
        var notes = new List<NoteSummary>();
        foreach (var n in dto.Notes ?? []) notes.Add(n with { ElectronicStatus = (await einv.GetAsync(c, n.Id, ct))?.Status });
        dto = dto with { Notes = notes };
        await using (var q = new NpgsqlCommand("select perception_amount from sales.invoices where id = @id", c))
        { q.Parameters.AddWithValue("id", id); dto = dto with { PerceptionAmount = (decimal)(await q.ExecuteScalarAsync(ct))! }; }
        return await einv.GetAsync(c, id, ct) is { } e ? dto with { Electronic = Status(e) } : dto;
    }
}
