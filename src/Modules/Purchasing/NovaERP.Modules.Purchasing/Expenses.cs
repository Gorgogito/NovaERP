using NovaERP.BuildingBlocks.Persistence;
using System.Globalization;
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

/// <summary>
/// Gastos que no pasan por orden de compra. Solo factura y recibo de servicios públicos dan crédito fiscal; boleta y ticket van íntegros
/// al gasto; el recibo por honorarios puede estar sujeto a retención de cuarta categoría, que se practica al pagarlo.
/// </summary>
internal static partial class Endpoints
{
    private static void MapExpenses(RouteGroupBuilder g)
    {
        g.MapPost("/expenses", (ExpenseRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, IPartnerLookup partners, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit, IInventoryPosting inventory) =>
            db.RunAsync(ctx, c => CreateExpense(r, ctx, c, pars, partners, journal, openItems, audit, inventory))).RequireAuthorization(PurchasingPermissions.Bill);
        g.MapGet("/expenses", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(await ExpensePageAsync(c, ctx.Response, ListPage.From(ctx.Request), ctx.RequestAborted)))).RequireAuthorization(PurchasingPermissions.Read);
        g.MapPost("/expenses/{id:guid}/reverse", (Guid id, ReversePurchaseRequest r, HttpContext ctx, ITenantDatabase db, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit, IInventoryPosting inventory) =>
            db.RunAsync(ctx, c => ReverseExpense(id, r, ctx, c, journal, openItems, audit, inventory))).RequireAuthorization(PurchasingPermissions.Reverse);
    }

    private const string ExpenseColumns =
        "id, doc_type_code, series || '-' || doc_number, partner_name, issue_date, due_date, account_code, description, base, igv, total, withholding, journal_number, reversed_at is not null, inventory_number";

    private static ExpenseDto ReadExpense(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetFieldValue<DateOnly>(4), r.GetFieldValue<DateOnly>(5), r.GetString(6), r.GetString(7),
            r.GetDecimal(8), r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetString(12), r.GetBoolean(13), r.IsDBNull(14) ? null : r.GetString(14));

    private static async Task<ExpenseDto> ExpenseAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"select {ExpenseColumns} from purchasing.expenses where id = @id", c);
        cmd.Parameters.AddWithValue("id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadExpense(r) : throw new InvalidOperationException($"No existe el gasto {id}.");
    }

    private static async Task<IReadOnlyList<ExpenseDto>> ExpensePageAsync(NpgsqlConnection c, HttpResponse response, ListPage page, CancellationToken ct) =>
        await page.ReadAsync(c, response, ExpenseColumns, "from purchasing.expenses where true",
            ["series || '-' || doc_number", "partner_name", "partner_doc_number", "description", "account_code", "to_char(issue_date, 'DD/MM/YYYY')", "total::text"],
            new Dictionary<string, string>
            {
                ["number"] = "series || '-' || doc_number", ["type"] = "doc_type_code", ["partner"] = "partner_name", ["date"] = "issue_date",
                ["account"] = "account_code", ["total"] = "total", ["withholding"] = "withholding", ["status"] = "reversed_at is not null",
            },
            "created_at desc", "id", null, ReadExpense, ct);

    private static async Task<decimal> NumberParameter(NpgsqlConnection c, IParameters pars, string key, DateOnly date, CancellationToken ct) =>
        await pars.GetAsync(c, key, date, ct) is { } p && decimal.TryParse(p.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)
            ? v : decimal.Parse(PurchasingParameters.Defaults[key].Value, CultureInfo.InvariantCulture);

    private static async Task<IResult> CreateExpense(ExpenseRequest r, HttpContext ctx, NpgsqlConnection c, IParameters pars, IPartnerLookup partners, IJournalPosting journal,
        IOpenItems openItems, IAuditWriter audit, IInventoryPosting inventory)
    {
        var ct = ctx.RequestAborted;
        var series = r.Series?.Trim().ToUpperInvariant() ?? "";
        var docNumber = r.Number?.Trim() ?? "";
        var description = r.Description?.Trim() ?? "";
        var account = r.AccountCode?.Trim() ?? "";
        if (!ExpenseDocTypes.All.Contains(r.DocTypeCode)) return Problem(400, "Tipo de comprobante: 01 factura, 02 recibo por honorarios, 03 boleta, 12 ticket o 14 servicios públicos.");
        if (!SupplierSeries().IsMatch(series) || !SupplierNumber().IsMatch(docNumber) || long.Parse(docNumber) == 0) return Problem(400, "Serie o número del comprobante inválido.");
        if (r.IssueDate.Year < 2000 || r.IssueDate > PeruTime.Today) return Problem(400, "La fecha de emisión no puede ser futura.");
        var posting = r.PostingDate ?? PeruTime.Today;
        if (posting < r.IssueDate || posting > PeruTime.Today) return Problem(400, "La fecha de registro debe estar entre la emisión y hoy.");
        if (description.Length is < 3 or > 200) return Problem(400, "Describa el gasto (3 a 200 caracteres).");
        if (!account.StartsWith('6') || !account.All(char.IsAsciiDigit)) return Problem(400, "La cuenta del gasto debe ser del elemento 6 (p. ej. 632 o 636).");
        if (r.Amount <= 0 || decimal.Round(r.Amount, 2) != r.Amount || r.Amount > 99_999_999m) return Problem(400, "Importe inválido (mayor que cero, 2 decimales).");

        if (r.Freight is { } f)
        {
            if (!account.StartsWith(FreightAccountPrefix, StringComparison.Ordinal)) return Problem(400, "El flete vinculado a compras va a una cuenta de costos vinculados (609).");
            if (f.ReceiptIds is not { Count: > 0 and <= 50 }) return Problem(400, "Indique las recepciones que transportó (hasta 50).");
            if (f.Basis is not (FreightBasis.Value or FreightBasis.Quantity)) return Problem(400, "Base de reparto: value (valor) o quantity (cantidad).");
        }

        var partner = await partners.GetAsync(c, r.PartnerId, ct);
        if (partner is null || !partner.IsActive || !partner.IsSupplier) return Problem(400, "El proveedor no existe, está inactivo o no está marcado como proveedor.");
        if (r.DocTypeCode == "01" && partner.DocType != "6") return Problem(409, "Una factura requiere un proveedor con RUC.");

        var credit = ExpenseDocTypes.GivesTaxCredit(r.DocTypeCode);
        var taxed = credit && r.Taxed;
        decimal igv = 0;
        if (taxed)
        {
            if (await IgvRateAsync(c, pars, r.IssueDate, ct) is not { } rate) return Problem(409, "Falta configurar la tasa del IGV.");
            igv = PurchaseAmounts.R2(r.Amount * rate);
            if (r.Igv is { } stated)
            {
                if (stated < 0 || decimal.Round(stated, 2) != stated || Math.Abs(stated - igv) > 1.00m) return Problem(400, $"El IGV indicado no corresponde: es {igv:0.00}.");
                igv = stated;
            }
        }
        var total = r.Amount + igv;

        // Retención de cuarta categoría: solo recibos por honorarios sobre el monto mínimo y sin constancia de suspensión.
        decimal withholdingRate = 0;
        if (r.DocTypeCode == ExpenseDocTypes.Fees && !r.WithholdingSuspended && total > await NumberParameter(c, pars, PurchasingParameters.FeesWithholdingFrom, r.IssueDate, ct))
            withholdingRate = await NumberParameter(c, pars, PurchasingParameters.FeesWithholdingRate, r.IssueDate, ct);

        var payable = (await pars.GetAsync(c, r.DocTypeCode == ExpenseDocTypes.Fees ? PurchasingParameters.FeesPayable : PurchasingParameters.Payable, posting, ct))?.Value;
        var igvAcc = (await pars.GetAsync(c, PurchasingParameters.Igv, posting, ct))?.Value;
        var withholdingAcc = (await pars.GetAsync(c, PurchasingParameters.FeesWithholding, posting, ct))?.Value;
        if (payable is null || igvAcc is null || (withholdingRate > 0 && withholdingAcc is null)) return Problem(409, "Faltan cuentas contables de compras. Complete la configuración de compras.");

        var due = r.DueDate ?? r.IssueDate.AddDays(partner.PaymentTermsDays);
        if (due < r.IssueDate) return Problem(400, "El vencimiento no puede ser anterior a la emisión.");
        var number = $"{series}-{long.Parse(docNumber)}";
        decimal detraction = 0;
        if (!string.IsNullOrWhiteSpace(r.DetractionCode))
        {
            if (r.DocTypeCode != "01") return Problem(409, "La detracción se aplica a gastos sustentados con factura.");
            var spot = await Detractions.ComputeAsync(pars, c, r.DetractionCode, total, r.IssueDate, ct, r.ReferenceValue ?? 0m);
            if (spot.Error is not null) return Problem(409, spot.Error);
            detraction = spot.Amount;
        }

        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var dup = new NpgsqlCommand("""
            select 1 from purchasing.expenses where partner_id = @p and doc_type_code = @t and series = @s and doc_number = @n and reversed_at is null
            union all select 1 from purchasing.invoices where partner_id = @p and doc_type_code = @t and series = @s and doc_number = @n and reversed_at is null
            """, c, tx))
        {
            dup.Parameters.AddWithValue("p", r.PartnerId); dup.Parameters.AddWithValue("t", r.DocTypeCode); dup.Parameters.AddWithValue("s", series); dup.Parameters.AddWithValue("n", long.Parse(docNumber));
            if (await dup.ExecuteScalarAsync(ct) is not null) return Problem(409, $"El comprobante {number} de este proveedor ya está registrado.");
        }

        var document = JournalDocument.For(partner.DocType, partner.DocNumber, r.DocTypeCode, number, r.IssueDate, due);
        var jl = new List<JournalLineDraft> { new(account, r.Amount, 0, description) };
        if (igv > 0) jl.Add(new(igvAcc, igv, 0, $"IGV {number}"));
        jl.Add(new(payable, 0, total, $"Por pagar {number} — {partner.Name}"));
        // Flete como costo: sube el valor del stock que quede de lo recibido; lo ya vendido corrige el costo de ventas.
        List<FreightShare> shares = [];
        PostedMovement? movement = null;
        if (r.Freight is not null)
        {
            // Sin crédito fiscal (boleta o ticket) todo el comprobante es costo.
            var cost = r.Amount;
            var (allocated, problem) = await AllocateFreightAsync(c, tx, r.Freight, cost, ct);
            if (problem is not null) return Problem(409, problem);
            shares = allocated;
            var variation = (await pars.GetAsync(c, PurchasingParameters.StockVariation, posting, ct))?.Value;
            var inventoryAcc = (await pars.GetAsync(c, PurchasingParameters.Inventory, posting, ct))?.Value;
            var costOfSales = (await pars.GetAsync(c, PurchasingParameters.CostOfSales, posting, ct))?.Value;
            if (variation is null || inventoryAcc is null || costOfSales is null) return Problem(409, "Faltan cuentas contables de compras. Complete la configuración de compras.");
            var draft = new MovementDraft(MovementKinds.ValueAdjustment, posting, $"Flete {number}", "purchasing.freight", number,
                shares.GroupBy(s => (s.ItemId, s.WarehouseId)).Where(x => x.Sum(s => s.Value) != 0)
                    .Select(x => new MovementLineDraft(x.Key.ItemId, x.Key.WarehouseId, x.Sum(s => s.Quantity), ValueDelta: x.Sum(s => s.Value))).ToList());
            var mv = await inventory.PostAsync(c, tx, draft, CurrentUser.Id(ctx), ct);
            if (!mv.Ok) return Problem(409, $"Inventario: {mv.Error}");
            movement = mv.Movement;
            var stocked = movement!.Lines.Sum(l => l.ValueDelta);
            jl.Add(new(variation, 0, cost, $"Variación de existencias {number}"));
            if (stocked > 0) jl.Add(new(inventoryAcc, stocked, 0, $"Flete al costo {number}"));
            if (cost > stocked) jl.Add(new(costOfSales, cost - stocked, 0, $"Costo de ventas {number}"));
        }
        var je = await journal.PostAsync(c, tx, new(posting, $"Gasto {number} — {partner.Name}", "purchasing.expense", number, jl, document), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        var id = Guid.NewGuid();
        var withholding = PurchaseAmounts.R2(total * withholdingRate);
        await using (var ins = new NpgsqlCommand("""
            insert into purchasing.expenses(id, partner_id, partner_name, partner_doc_type, partner_doc_number, doc_type_code, series, doc_number, issue_date, due_date, posting_date, account_code,
                                            description, base, taxed, igv, total, withholding_rate, withholding, journal_entry_id, journal_number, created_by, detraction_code, detraction_amount, inventory_movement_id, inventory_number)
            values (@id, @p, @pn, @pdt, @pdn, @t, @s, @num, @d, @due, @post, @acc, @desc, @base, @taxed, @igv, @tot, @wr, @w, @je, @jn, @by, @dc, @da, @mv, @mn)
            """, c, tx))
        {
            ins.Parameters.AddWithValue("mv", (object?)movement?.Id ?? DBNull.Value); ins.Parameters.AddWithValue("mn", (object?)movement?.Number ?? DBNull.Value);
            ins.Parameters.AddWithValue("dc", detraction > 0 ? r.DetractionCode! : DBNull.Value); ins.Parameters.AddWithValue("da", detraction);
            ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("p", partner.Id); ins.Parameters.AddWithValue("pn", partner.Name); ins.Parameters.AddWithValue("pdt", partner.DocType);
            ins.Parameters.AddWithValue("pdn", (object?)partner.DocNumber ?? DBNull.Value); ins.Parameters.AddWithValue("t", r.DocTypeCode); ins.Parameters.AddWithValue("s", series);
            ins.Parameters.AddWithValue("num", long.Parse(docNumber)); ins.Parameters.AddWithValue("d", r.IssueDate); ins.Parameters.AddWithValue("due", due); ins.Parameters.AddWithValue("post", posting);
            ins.Parameters.AddWithValue("acc", account); ins.Parameters.AddWithValue("desc", description); ins.Parameters.AddWithValue("base", r.Amount); ins.Parameters.AddWithValue("taxed", taxed);
            ins.Parameters.AddWithValue("igv", igv); ins.Parameters.AddWithValue("tot", total); ins.Parameters.AddWithValue("wr", withholdingRate); ins.Parameters.AddWithValue("w", withholding);
            ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number); ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        foreach (var group in shares.GroupBy(s => s.ReceiptId))
        {
            await using var al = new NpgsqlCommand("insert into purchasing.freight_allocations(expense_id, receipt_id, amount) values (@e, @r, @a)", c, tx);
            al.Parameters.AddWithValue("e", id); al.Parameters.AddWithValue("r", group.Key); al.Parameters.AddWithValue("a", group.Sum(s => s.Value));
            await al.ExecuteNonQueryAsync(ct);
        }
        await openItems.AddAsync(c, tx, new(id, OpenItemKinds.Payable, partner.Id, partner.Name, r.DocTypeCode, number, r.IssueDate, due, total, payable, partner.DocType, partner.DocNumber,
            withholdingRate, withholdingRate > 0 ? withholdingAcc : null, detraction), ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.expense", "purchase_expense", id.ToString(), new { number, total, withholding, journal = je.Entry.Number }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/purchasing/expenses/{id}", await ExpenseAsync(c, id, ct));
    }

    private static async Task<IResult> ReverseExpense(Guid id, ReversePurchaseRequest r, HttpContext ctx, NpgsqlConnection c, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit,
        IInventoryPosting inventory)
    {
        var ct = ctx.RequestAborted;
        var reason = r.Reason?.Trim() ?? "";
        if (reason.Length is < 3 or > 200) return Problem(400, "Indique el motivo de la anulación (3 a 200 caracteres).");

        await using var tx = await c.BeginTransactionAsync(ct);
        Guid entry; string number; Guid? movement;
        await using (var q = new NpgsqlCommand("select journal_entry_id, series || '-' || doc_number, reversed_at is not null, inventory_movement_id from purchasing.expenses where id = @id for update", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Results.NotFound();
            if (rd.GetBoolean(2)) return Problem(409, "El gasto ya está anulado.");
            entry = rd.GetGuid(0); number = rd.GetString(1); movement = rd.IsDBNull(3) ? null : rd.GetGuid(3);
        }
        if (await openItems.AppliedAsync(c, tx, id, ct) != 0) return Problem(409, "El gasto tiene pagos aplicados: anule primero los pagos.");
        if (movement is { } m)
        {
            var back = await inventory.ReverseAsync(c, tx, m, PeruTime.Today, $"Anulación de {number}: {reason}", CurrentUser.Id(ctx), ct);
            if (!back.Ok) return Problem(409, $"Inventario: {back.Error}");
        }
        var je = await journal.ReverseAsync(c, tx, entry, PeruTime.Today, $"Anulación de {number}: {reason}", CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        await using (var up = new NpgsqlCommand("update purchasing.expenses set reversed_at = now(), reversal_reason = @r where id = @id", c, tx))
        { up.Parameters.AddWithValue("id", id); up.Parameters.AddWithValue("r", reason); await up.ExecuteNonQueryAsync(ct); }
        await openItems.CancelAsync(c, tx, id, ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.reverse_expense", "purchase_expense", id.ToString(), new { number, reason }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await ExpenseAsync(c, id, ct));
    }
}
