using NovaERP.BuildingBlocks.Persistence;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Approvals.Contracts;
using NovaERP.Modules.MasterData.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Purchasing.Contracts;

namespace NovaERP.Modules.Purchasing;

internal static partial class Endpoints
{
    private const string ApprovalDocType = "purchasing.order";
    private const int MaxLines = 200;
    private static IResult Problem(int status, string m) => Results.Problem(m, statusCode: status);

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/purchasing");
        MapDocuments(g);

        g.MapGet("/orders", (HttpContext ctx, ITenantDatabase db, string? status) =>
            db.RunAsync(ctx, async c => Results.Ok(await ListPage.From(ctx.Request).ReadAsync(c, ctx.Response,
                "id, number, status, partner_name, issue_date, total, currency_code",
                "from purchasing.orders where (@s::text is null or status = @s::text)",
                ["number", "partner_name", "partner_doc_number", "to_char(issue_date, 'DD/MM/YYYY')", "total::text"],
                new Dictionary<string, string> { ["number"] = "number", ["partner"] = "partner_name", ["date"] = "issue_date", ["status"] = "status", ["total"] = "total" },
                "created_at desc", "id",
                p => p.AddWithValue("s", (object?)status ?? DBNull.Value),
                r => new PurchaseOrderSummary(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetFieldValue<DateOnly>(4), r.GetDecimal(5), r.GetString(6)),
                ctx.RequestAborted)))).RequireAuthorization(PurchasingPermissions.Read);
        g.MapGet("/orders/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => await Store.OrderDtoAsync(c, id, ctx.RequestAborted) is { } d ? Results.Ok(d) : Results.NotFound())).RequireAuthorization(PurchasingPermissions.Read);

        g.MapPost("/orders", (SavePurchaseOrderRequest r, HttpContext ctx, ITenantDatabase db, IPartnerLookup partners, IItemLookup items, IParameters pars, INumberSeries numbering, IAuditWriter audit, IApprovalGate gate) =>
            db.RunAsync(ctx, c => Save(null, r, ctx, c, partners, items, pars, numbering, audit, gate))).RequireAuthorization(PurchasingPermissions.Manage);
        g.MapPut("/orders/{id:guid}", (Guid id, SavePurchaseOrderRequest r, HttpContext ctx, ITenantDatabase db, IPartnerLookup partners, IItemLookup items, IParameters pars, INumberSeries numbering, IAuditWriter audit, IApprovalGate gate) =>
            db.RunAsync(ctx, c => Save(id, r, ctx, c, partners, items, pars, numbering, audit, gate))).RequireAuthorization(PurchasingPermissions.Manage);

        g.MapPost("/orders/{id:guid}/confirm", (Guid id, HttpContext ctx, ITenantDatabase db, IApprovalGate gate, IAuditWriter audit, IExchangeRates rates) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var h = await Store.OrderAsync(c, tx, id, true, ct);
                if (h is null) return Results.NotFound();
                if (h.Status is not (PurchaseStatuses.Draft or PurchaseStatuses.PendingApproval)) return Problem(409, $"Una orden en estado '{h.Status}' no puede confirmarse.");
                var lines = await Store.LinesAsync(c, tx, id, ct);
                // Los límites de aprobación están en soles.
                var (rate, noRate) = await RateAsync(c, rates, h.Currency, PeruTime.Today, ct);
                if (noRate is not null) return Problem(409, noRate);
                var facts = new Dictionary<string, decimal> { [ApprovalFacts.Amount] = ForeignCurrencies.ToLocal(h.Total, rate), [ApprovalFacts.DiscountPct] = lines.Max(l => l.Disc) };
                var snapshot = JsonSerializer.Serialize(new { h.Number, h.PartnerName, h.Total, lines = lines.Select(l => new { l.ItemCode, l.Qty, l.Price, l.Disc }) });
                var outcome = await gate.EvaluateAsync(c, tx, new(ApprovalDocType, id, h.Number, CurrentUser.Id(ctx), CurrentUser.Username(ctx), facts, snapshot), ct);
                var confirmed = outcome.State is ApprovalStates.NotRequired or ApprovalStates.Approved;
                await Store.SetStatusAsync(c, tx, id, confirmed ? PurchaseStatuses.Confirmed : PurchaseStatuses.PendingApproval, confirmed ? null : outcome.RequestId, ct);
                await audit.WriteAsync(c, tx, ctx, "purchasing.confirm", "purchase_order", id.ToString(), new { h.Number, outcome = outcome.State }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.OrderDtoAsync(c, id, ct));
            })).RequireAuthorization(PurchasingPermissions.Confirm);

        // Cancelar: solo si no entró ni se facturó nada.
        g.MapPost("/orders/{id:guid}/cancel", (Guid id, HttpContext ctx, ITenantDatabase db, IApprovalGate gate, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var h = await Store.OrderAsync(c, tx, id, true, ct);
                if (h is null) return Results.NotFound();
                if (h.Status is PurchaseStatuses.Closed or PurchaseStatuses.Cancelled) return Problem(409, "La orden ya no puede cancelarse.");
                if ((await Store.LinesAsync(c, tx, id, ct)).Any(l => l.Received > 0 || l.Billed > 0)) return Problem(409, "La orden ya tiene recepciones o facturas: ciérrela en lugar de cancelarla.");
                if ((await Advances.ListAsync(c, tx, id, ct)).Count > 0) return Problem(409, "La orden tiene anticipos registrados: anúlelos antes de cancelarla.");
                await gate.CancelPendingAsync(c, tx, ApprovalDocType, id, ct);
                await Store.SetStatusAsync(c, tx, id, PurchaseStatuses.Cancelled, null, ct);
                await audit.WriteAsync(c, tx, ctx, "purchasing.cancel", "purchase_order", id.ToString(), new { h.Number }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.OrderDtoAsync(c, id, ct));
            })).RequireAuthorization(PurchasingPermissions.Manage);

        // Cerrar: lo que falta recibir se da por no atendido. Lo recibido debe estar facturado.
        g.MapPost("/orders/{id:guid}/close", (Guid id, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                await using var tx = await c.BeginTransactionAsync(ct);
                var h = await Store.OrderAsync(c, tx, id, true, ct);
                if (h is null) return Results.NotFound();
                if ((await Advances.ListAsync(c, tx, id, ct)).Any(a => !a.Applied)) return Problem(409, "La orden tiene anticipos sin aplicar: descuéntelos en una factura o anúlelos.");
                if (h.Status != PurchaseStatuses.Confirmed) return Problem(409, "Solo se cierra una orden confirmada.");
                var lines = await Store.LinesAsync(c, tx, id, ct);
                if (lines.Any(l => l.IsStock && l.Received > l.Billed)) return Problem(409, "Hay mercadería recibida sin facturar: registre la factura o revierta la recepción.");
                await Store.SetStatusAsync(c, tx, id, PurchaseStatuses.Closed, h.ApprovalRequestId, ct);
                await audit.WriteAsync(c, tx, ctx, "purchasing.close", "purchase_order", id.ToString(), new { h.Number }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await Store.OrderDtoAsync(c, id, ct));
            })).RequireAuthorization(PurchasingPermissions.Manage);

        // ---------- configuración ----------
        g.MapGet("/setup", (HttpContext ctx, ITenantDatabase db, IParameters pars, IAccountingBooks books) =>
            db.RunAsync(ctx, async c => Results.Ok(await SetupStatusAsync(c, pars, books, ctx.RequestAborted)))).RequireAuthorization(PurchasingPermissions.Read);
        g.MapPost("/setup/apply-defaults", (HttpContext ctx, ITenantDatabase db, IParameters pars, IAccountingBooks books, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var igvAccount = await books.ResolveAsync(c, IgvAccounts.Own, ct);
                await using var tx = await c.BeginTransactionAsync(ct);
                var added = new List<string>();
                foreach (var (key, (value, source)) in PurchasingParameters.Defaults)
                    if (await pars.GetAsync(c, key, PeruTime.Today, ct) is null && await pars.AddAsync(c, tx, key, new DateOnly(2000, 1, 1), key == PurchasingParameters.Igv ? igvAccount : await books.DetailAsync(c, value, ct), source, CurrentUser.Id(ctx), ct)) added.Add(key);
                await audit.WriteAsync(c, tx, ctx, "purchasing.setup", "purchasing_setup", "defaults", new { added }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await SetupStatusAsync(c, pars, books, ct));
            })).RequireAuthorization(PurchasingPermissions.Setup);
    }

    private static async Task<PurchaseSetupStatus> SetupStatusAsync(NpgsqlConnection c, IParameters pars, IAccountingBooks books, CancellationToken ct)
    {
        var igvAccount = await books.ResolveAsync(c, IgvAccounts.Own, ct);
        var items = new List<PurchaseSetupItem>();
        foreach (var (key, (value, source)) in PurchasingParameters.Defaults)
            items.Add(new(key, (await pars.GetAsync(c, key, PeruTime.Today, ct))?.Value, key == PurchasingParameters.Igv ? igvAccount : await books.DetailAsync(c, value, ct), source));
        return new(items.All(i => i.CurrentValue is not null), items);
    }

    /// <summary>Tipo de cambio venta a la fecha; 1 en soles.</summary>
    private static async Task<(decimal Rate, string? Error)> RateAsync(NpgsqlConnection c, IExchangeRates rates, string currency, DateOnly date, CancellationToken ct)
    {
        if (currency == ForeignCurrencies.Local) return (1m, null);
        var rate = await rates.OnAsync(c, currency, date, ct);
        return rate is null ? (0m, $"Registre el tipo de cambio de {currency} al {date:dd/MM/yyyy} (o anterior).") : (rate.Sell, null);
    }

    private static async Task<decimal?> IgvRateAsync(NpgsqlConnection c, IParameters pars, DateOnly date, CancellationToken ct) =>
        await pars.GetAsync(c, PurchasingParameters.IgvRate, date, ct) is { } p && decimal.TryParse(p.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) && rate is >= 0 and <= 1 ? rate : null;

    private static string? Validate(SavePurchaseOrderRequest r)
    {
        if (r.PartnerId == Guid.Empty) return "Indique el proveedor.";
        if (r.IssueDate.Year < 2000 || r.IssueDate > PeruTime.Today) return "Fecha de la orden inválida (no puede ser futura).";
        if (r.ExpectedDate is { } e && e < r.IssueDate) return "La fecha esperada no puede ser anterior a la orden.";
        if (r.Notes is { Length: > 1000 }) return "Las notas son demasiado largas.";
        if (r.Lines is null || r.Lines.Count == 0) return "Agregue al menos una línea.";
        if (r.Lines.Count > MaxLines) return $"Máximo {MaxLines} líneas.";
        for (var i = 0; i < r.Lines.Count; i++)
        {
            var l = r.Lines[i]; var n = i + 1;
            if (l.ItemId == Guid.Empty) return $"Línea {n}: falta el artículo.";
            if (l.Quantity <= 0 || decimal.Round(l.Quantity, 4) != l.Quantity || l.Quantity > 99_999_999m) return $"Línea {n}: cantidad inválida (mayor que 0, hasta 4 decimales).";
            if (l.UnitPrice <= 0 || decimal.Round(l.UnitPrice, 4) != l.UnitPrice || l.UnitPrice > 99_999_999m) return $"Línea {n}: precio inválido (mayor que 0, hasta 4 decimales).";
            if (l.DiscountPct is < 0 or >= 100 || decimal.Round(l.DiscountPct, 2) != l.DiscountPct) return $"Línea {n}: descuento inválido (de 0 a menos de 100, 2 decimales).";
        }
        return null;
    }

    private static async Task<IResult> Save(Guid? id, SavePurchaseOrderRequest r, HttpContext ctx, NpgsqlConnection c, IPartnerLookup partners, IItemLookup items, IParameters pars,
        INumberSeries numbering, IAuditWriter audit, IApprovalGate gate)
    {
        var ct = ctx.RequestAborted;
        if (Validate(r) is { } why) return Problem(400, why);
        var currency = r.CurrencyCode ?? ForeignCurrencies.Local;
        if (currency is not ("PEN" or "USD" or "EUR")) return Problem(400, "Moneda no admitida (PEN, USD o EUR).");
        var p = await partners.GetAsync(c, r.PartnerId, ct);
        if (p is null || !p.IsActive || !p.IsSupplier) return Problem(400, "El proveedor no existe, está inactivo o no está marcado como proveedor.");
        if (await IgvRateAsync(c, pars, r.IssueDate, ct) is not { } rate) return Problem(400, "Falta configurar la tasa del IGV (parámetro tax.igv_rate). Use la configuración de compras.");

        var found = await items.FindAsync(c, r.Lines.Select(l => l.ItemId), ct);
        var rows = new List<(int N, ItemInfo Item, PurchaseLineInput Input, decimal Net)>();
        for (var i = 0; i < r.Lines.Count; i++)
        {
            var l = r.Lines[i]; var n = i + 1;
            if (!found.TryGetValue(l.ItemId, out var it) || !it.IsActive) return Problem(400, $"Línea {n}: el artículo no existe o está inactivo.");
            if (!it.IsPurchased) return Problem(400, $"Línea {n}: el artículo {it.Code} no está marcado para compra.");
            if (it.Kind == "inventory" && l.WarehouseId is null) return Problem(400, $"Línea {n}: indique el almacén de ingreso para el artículo {it.Code}.");
            var net = PurchaseAmounts.LineNet(l.Quantity, l.UnitPrice, l.DiscountPct);
            if (net <= 0) return Problem(400, $"Línea {n}: el importe debe ser mayor que cero.");
            rows.Add((n, it, l, net));
        }
        // Un proveedor del exterior no factura IGV: el de la mercadería se paga en aduana con la DAM.
        var abroad = currency != ForeignCurrencies.Local && p.DocType != "6";
        string Affectation(ItemInfo it) => abroad ? "unaffected" : it.TaxAffectation;
        decimal Sum(string aff) => rows.Where(x => Affectation(x.Item) == aff).Sum(x => x.Net);
        decimal taxable = Sum("taxed"), exempt = Sum("exempt"), unaffected = rows.Sum(x => x.Net) - taxable - exempt;
        var igv = PurchaseAmounts.R2(taxable * rate);

        await using var tx = await c.BeginTransactionAsync(ct);
        var orderId = id ?? Guid.NewGuid();
        string number;
        if (id is null)
        {
            await numbering.EnsureAsync(c, tx, "purchasing.order", "OC", ct);
            number = (await numbering.NextAsync(c, tx, "purchasing.order", "OC", ct)).Formatted;
        }
        else
        {
            var cur = await Store.OrderAsync(c, tx, orderId, true, ct);
            if (cur is null) return Results.NotFound();
            if (cur.Status is not (PurchaseStatuses.Draft or PurchaseStatuses.PendingApproval)) return Problem(409, $"Una orden en estado '{cur.Status}' no se edita.");
            await gate.CancelPendingAsync(c, tx, ApprovalDocType, orderId, ct);          // editar reinicia el proceso de aprobación
            number = cur.Number;
        }

        await using (var cmd = new NpgsqlCommand("""
            insert into purchasing.orders(id, number, status, partner_id, partner_name, partner_doc_type, partner_doc_number, issue_date, expected_date, notes, taxable, exempt, unaffected, igv, total, created_by, currency_code)
            values (@id, @num, 'draft', @p, @pn, @pdt, @pdn, @d, @e, @no, @tx, @ex, @un, @igv, @tot, @by, @cur)
            on conflict (id) do update set status = 'draft', partner_id = excluded.partner_id, partner_name = excluded.partner_name, partner_doc_type = excluded.partner_doc_type,
                partner_doc_number = excluded.partner_doc_number, issue_date = excluded.issue_date, expected_date = excluded.expected_date, notes = excluded.notes,
                taxable = excluded.taxable, exempt = excluded.exempt, unaffected = excluded.unaffected, igv = excluded.igv, total = excluded.total, currency_code = excluded.currency_code, approval_request_id = null
            """, c, tx))
        {
            cmd.Parameters.AddWithValue("id", orderId); cmd.Parameters.AddWithValue("num", number); cmd.Parameters.AddWithValue("p", p.Id); cmd.Parameters.AddWithValue("pn", p.Name);
            cmd.Parameters.AddWithValue("pdt", p.DocType); cmd.Parameters.AddWithValue("pdn", (object?)p.DocNumber ?? DBNull.Value); cmd.Parameters.AddWithValue("d", r.IssueDate);
            cmd.Parameters.AddWithValue("e", (object?)r.ExpectedDate ?? DBNull.Value); cmd.Parameters.AddWithValue("no", (object?)r.Notes?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("tx", taxable); cmd.Parameters.AddWithValue("ex", exempt); cmd.Parameters.AddWithValue("un", unaffected); cmd.Parameters.AddWithValue("igv", igv);
            cmd.Parameters.AddWithValue("cur", currency);
            cmd.Parameters.AddWithValue("tot", taxable + exempt + unaffected + igv); cmd.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await using (var del = new NpgsqlCommand("delete from purchasing.order_lines where order_id = @id", c, tx)) { del.Parameters.AddWithValue("id", orderId); await del.ExecuteNonQueryAsync(ct); }
        foreach (var (n, it, l, net) in rows)
        {
            await using var ins = new NpgsqlCommand("insert into purchasing.order_lines(order_id, line_no, item_id, item_code, description, uom_code, warehouse_id, kind, quantity, unit_price, discount_pct, affectation, net_amount) values (@o, @n, @i, @c, @d, @u, @w, @k, @q, @p, @ds, @a, @net)", c, tx);
            ins.Parameters.AddWithValue("o", orderId); ins.Parameters.AddWithValue("n", n); ins.Parameters.AddWithValue("i", it.Id); ins.Parameters.AddWithValue("c", it.Code);
            ins.Parameters.AddWithValue("d", it.Name); ins.Parameters.AddWithValue("u", it.UomCode); ins.Parameters.AddWithValue("w", it.Kind == "inventory" ? l.WarehouseId! : DBNull.Value);
            ins.Parameters.AddWithValue("k", it.Kind); ins.Parameters.AddWithValue("q", l.Quantity); ins.Parameters.AddWithValue("p", l.UnitPrice); ins.Parameters.AddWithValue("ds", l.DiscountPct);
            ins.Parameters.AddWithValue("a", Affectation(it)); ins.Parameters.AddWithValue("net", net);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await audit.WriteAsync(c, tx, ctx, id is null ? "purchasing.create" : "purchasing.update", "purchase_order", orderId.ToString(), new { number, total = taxable + exempt + unaffected + igv }, ct);
        await tx.CommitAsync(ct);
        var dto = await Store.OrderDtoAsync(c, orderId, ct);
        return id is null ? Results.Created($"/api/purchasing/orders/{orderId}", dto) : Results.Ok(dto);
    }
}
