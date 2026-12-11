using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Purchasing.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Purchasing;

/// <summary>
/// Notas del proveedor: devolución (sale mercadería), rebaja y aumento de precio (cambian el valor del stock que queda; lo ya vendido
/// va al costo de ventas). Cada una con su asiento y su efecto en la deuda, en una sola transacción.
/// </summary>
internal static partial class Endpoints
{
    private sealed record InvoicedLine(int LineNo, string Aff, decimal Qty, decimal Net, Guid ItemId, Guid? WarehouseId, string Kind,
        decimal ReturnedQty, decimal ReturnedNet, decimal Discounted, decimal Increased);

    private static void MapSupplierNotes(RouteGroupBuilder g)
    {
        g.MapPost("/invoices/{id:guid}/notes", (Guid id, SupplierNoteRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, IInventoryPosting inventory, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => CreateSupplierNote(id, r, ctx, c, pars, inventory, journal, openItems, audit))).RequireAuthorization(PurchasingPermissions.Bill);
        g.MapGet("/invoices/{id:guid}/notes", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(await SupplierNotesAsync(c, id, null, ctx.RequestAborted)))).RequireAuthorization(PurchasingPermissions.Read);
        g.MapPost("/notes/{id:guid}/reverse", (Guid id, ReversePurchaseRequest r, HttpContext ctx, ITenantDatabase db, IInventoryPosting inventory, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => ReverseSupplierNote(id, r, ctx, c, inventory, journal, openItems, audit))).RequireAuthorization(PurchasingPermissions.Reverse);
    }

    private static async Task<IReadOnlyList<SupplierNoteDto>> SupplierNotesAsync(NpgsqlConnection c, Guid? invoiceId, Guid? id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            select id, invoice_id, doc_type_code, series || '-' || doc_number, reason, issue_date, taxable, exempt, unaffected, igv, total, journal_number, inventory_number, reversed_at is not null
            from purchasing.notes where (@i::uuid is null or invoice_id = @i::uuid) and (@id::uuid is null or id = @id::uuid) order by created_at
            """, c);
        cmd.Parameters.AddWithValue("i", (object?)invoiceId ?? DBNull.Value); cmd.Parameters.AddWithValue("id", (object?)id ?? DBNull.Value);
        var list = new List<SupplierNoteDto>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetFieldValue<DateOnly>(5), r.GetDecimal(6), r.GetDecimal(7), r.GetDecimal(8),
                r.GetDecimal(9), r.GetDecimal(10), r.GetString(11), r.IsDBNull(12) ? null : r.GetString(12), r.GetBoolean(13)));
        return list;
    }

    private static async Task<List<InvoicedLine>> InvoicedLinesAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid invoiceId, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("""
            select il.line_no, il.affectation, il.quantity, il.net_amount, ol.item_id, ol.warehouse_id, ol.kind,
                   coalesce(u.rq, 0), coalesce(u.rn, 0), coalesce(u.d, 0), coalesce(u.up, 0)
            from purchasing.invoice_lines il
            join purchasing.invoices i on i.id = il.invoice_id
            join purchasing.order_lines ol on ol.order_id = i.order_id and ol.line_no = il.line_no
            left join lateral (select sum(nl.quantity) filter (where n.reason = 'return') rq, sum(nl.net_amount) filter (where n.reason = 'return') rn,
                                      sum(nl.net_amount) filter (where n.reason = 'discount') d, sum(nl.net_amount) filter (where n.reason = 'price_increase') up
                               from purchasing.note_lines nl join purchasing.notes n on n.id = nl.note_id
                               where n.invoice_id = i.id and n.reversed_at is null and nl.line_no = il.line_no) u on true
            where il.invoice_id = @id order by il.line_no
            """, c, tx);
        q.Parameters.AddWithValue("id", invoiceId);
        var list = new List<InvoicedLine>();
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new(r.GetInt32(0), r.GetString(1), r.GetDecimal(2), r.GetDecimal(3), r.GetGuid(4), r.IsDBNull(5) ? null : r.GetGuid(5), r.GetString(6),
                r.GetDecimal(7), r.GetDecimal(8), r.GetDecimal(9), r.GetDecimal(10)));
        return list;
    }

    private static async Task<IResult> CreateSupplierNote(Guid invoiceId, SupplierNoteRequest r, HttpContext ctx, NpgsqlConnection c, IParameters pars, IInventoryPosting inventory,
        IJournalPosting journal, IOpenItems openItems, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var series = r.Series?.Trim().ToUpperInvariant() ?? "";
        var docNumber = r.Number?.Trim() ?? "";
        if (!SupplierNoteReasons.All.Contains(r.Reason)) return Problem(400, "Motivo: return (devolución), discount (rebaja) o price_increase (aumento de precio).");
        if (!SupplierSeries().IsMatch(series) || !SupplierNumber().IsMatch(docNumber) || long.Parse(docNumber) == 0) return Problem(400, "Serie o número de la nota inválido.");
        if (r.IssueDate.Year < 2000 || r.IssueDate > PeruTime.Today) return Problem(400, "La fecha de emisión no puede ser futura.");
        var posting = r.PostingDate ?? PeruTime.Today;
        if (posting < r.IssueDate || posting > PeruTime.Today) return Problem(400, "La fecha de registro debe estar entre la emisión y hoy.");
        if (r.Description is { Length: > 250 }) return Problem(400, "La descripción es demasiado larga.");
        if (r.Lines is null || r.Lines.Count == 0 || r.Lines.Select(l => l.LineNo).Distinct().Count() != r.Lines.Count) return Problem(400, "Indique las líneas, sin repetirlas.");

        await using var tx = await c.BeginTransactionAsync(ct);
        Guid partnerId; string partnerName, partnerDocType, invoiceNumber; string? partnerDocNumber; DateOnly invoiceDate; decimal invoiceIgv, invoiceTaxable;
        await using (var q = new NpgsqlCommand("""
            select i.partner_id, i.partner_name, o.partner_doc_type, i.partner_doc_number, i.series || '-' || i.doc_number, i.issue_date, i.igv, i.taxable, i.reversed_at is not null, i.is_advance or i.advance_total > 0, i.currency_code
            from purchasing.invoices i join purchasing.orders o on o.id = i.order_id where i.id = @id for update of i
            """, c, tx))
        {
            q.Parameters.AddWithValue("id", invoiceId);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Results.NotFound();
            if (rd.GetBoolean(8)) return Problem(409, "La factura está anulada.");
            if (rd.GetString(10) != "PEN") return Problem(409, "Las notas de proveedor en moneda extranjera aún no se soportan: anule la factura y regístrela de nuevo.");
            if (rd.GetBoolean(9)) return Problem(409, "Las notas sobre anticipos, o sobre facturas que los descontaron, aún no se soportan.");
            partnerId = rd.GetGuid(0); partnerName = rd.GetString(1); partnerDocType = rd.GetString(2);
            partnerDocNumber = rd.IsDBNull(3) ? null : rd.GetString(3); invoiceNumber = rd.GetString(4); invoiceDate = rd.GetFieldValue<DateOnly>(5);
            invoiceIgv = rd.GetDecimal(6); invoiceTaxable = rd.GetDecimal(7);
        }
        if (r.IssueDate < invoiceDate) return Problem(400, "La nota no puede tener fecha anterior a la factura.");

        var invoiced = await InvoicedLinesAsync(c, tx, invoiceId, ct);
        var lines = new List<(InvoicedLine Line, decimal Quantity, decimal Net)>();
        foreach (var input in r.Lines)
        {
            var l = invoiced.FirstOrDefault(x => x.LineNo == input.LineNo);
            if (l is null) return Problem(400, $"La línea {input.LineNo} no está en la factura.");
            var left = l.Net + l.Increased - l.ReturnedNet - l.Discounted;
            if (r.Reason == SupplierNoteReasons.Return)
            {
                var pending = l.Qty - l.ReturnedQty;
                if (input.Quantity is not { } q || q <= 0 || decimal.Round(q, 4) != q || q > pending) return Problem(400, $"Línea {l.LineNo}: cantidad inválida (quedan {pending:0.####}).");
                var net = PurchaseAmounts.Partial(l.Net, l.Qty, l.ReturnedQty, l.ReturnedNet, q);
                if (net <= 0 || net > left) return Problem(409, $"Línea {l.LineNo}: la devolución supera el importe que queda ({left:0.00}).");
                lines.Add((l, q, net));
            }
            else
            {
                if (input.Amount is not { } a || a <= 0 || decimal.Round(a, 2) != a || a > 99_999_999m) return Problem(400, $"Línea {l.LineNo}: importe inválido.");
                if (r.Reason == SupplierNoteReasons.Discount && a > left) return Problem(409, $"Línea {l.LineNo}: la rebaja supera el importe que queda ({left:0.00}).");
                lines.Add((l, 0m, a));
            }
        }

        decimal Sum(string aff) => lines.Where(x => x.Line.Aff == aff).Sum(x => x.Net);
        decimal taxable = Sum("taxed"), exempt = Sum("exempt"), unaffected = lines.Sum(x => x.Net) - taxable - exempt;
        // El IGV de la nota usa la proporción de la factura (la tasa vigente cuando se compró).
        var igv = invoiceTaxable == 0 ? 0 : PurchaseAmounts.R2(taxable * invoiceIgv / invoiceTaxable);
        if (r.Igv is { } stated)
        {
            if (stated < 0 || decimal.Round(stated, 2) != stated || Math.Abs(stated - igv) > 1.00m || (taxable == 0 && stated != 0)) return Problem(400, $"El IGV indicado no corresponde: según las líneas es {igv:0.00}.");
            igv = stated;
        }
        var total = taxable + exempt + unaffected + igv;
        var credit = r.Reason != SupplierNoteReasons.PriceIncrease;
        var docType = credit ? "07" : "08";
        var number = $"{series}-{long.Parse(docNumber)}";

        await using (var dup = new NpgsqlCommand("select 1 from purchasing.notes where partner_id = @p and doc_type_code = @t and series = @s and doc_number = @n and reversed_at is null", c, tx))
        {
            dup.Parameters.AddWithValue("p", partnerId); dup.Parameters.AddWithValue("t", docType); dup.Parameters.AddWithValue("s", series); dup.Parameters.AddWithValue("n", long.Parse(docNumber));
            if (await dup.ExecuteScalarAsync(ct) is not null) return Problem(409, $"La nota {number} de este proveedor ya está registrada.");
        }

        async Task<string?> Acc(string key) => (await pars.GetAsync(c, key, posting, ct))?.Value;
        var purchases = await Acc(PurchasingParameters.Purchases);
        var services = await Acc(PurchasingParameters.Services);
        var variation = await Acc(PurchasingParameters.StockVariation);
        var inventoryAcc = await Acc(PurchasingParameters.Inventory);
        var costOfSales = await Acc(PurchasingParameters.CostOfSales);
        var igvAcc = await Acc(PurchasingParameters.Igv);
        var payable = await Acc(PurchasingParameters.Payable);
        if (purchases is null || services is null || variation is null || inventoryAcc is null || costOfSales is null || igvAcc is null || payable is null)
            return Problem(409, "Faltan cuentas contables de compras. Complete la configuración de compras.");

        // Stock: salida de lo devuelto, o ajuste de valor de lo que quede.
        var stock = lines.Where(x => x.Line.Kind == "inventory").ToList();
        PostedMovement? movement = null;
        if (stock.Count > 0)
        {
            var draft = new MovementDraft(r.Reason == SupplierNoteReasons.Return ? MovementKinds.Issue : MovementKinds.ValueAdjustment, posting, $"Nota de proveedor {number}",
                "purchasing.note", number, stock.Select(x => r.Reason == SupplierNoteReasons.Return
                    ? new MovementLineDraft(x.Line.ItemId, x.Line.WarehouseId!.Value, x.Quantity)
                    : new MovementLineDraft(x.Line.ItemId, x.Line.WarehouseId!.Value, x.Line.Qty, ValueDelta: credit ? -x.Net : x.Net)).ToList());
            var mv = await inventory.PostAsync(c, tx, draft, CurrentUser.Id(ctx), ct);
            if (!mv.Ok) return Problem(409, $"Inventario: {mv.Error}");
            movement = mv.Movement;
        }

        // Asiento. Cada importe es positivo al debe y negativo al haber; la nota de débito invierte los signos.
        var text = $"{(credit ? "Nota de crédito" : "Nota de débito")} {number} (factura {invoiceNumber})";
        var jl = new List<JournalLineDraft>();
        void Add(string account, decimal debit, string description)
        {
            if (debit != 0) jl.Add(new(account, debit > 0 ? debit : 0, debit < 0 ? -debit : 0, description));
        }
        var sign = credit ? 1m : -1m;
        Add(payable, sign * total, text);
        Add(purchases, -sign * stock.Sum(x => x.Net), $"Compras {number}");
        Add(services, -sign * lines.Where(x => x.Line.Kind != "inventory").Sum(x => x.Net), $"Servicios {number}");
        Add(igvAcc, -sign * igv, $"IGV {number}");
        var moved = movement?.Lines.Sum(l => l.ValueDelta) ?? 0;                  // negativo: sale valor del stock
        if (r.Reason == SupplierNoteReasons.Return)
        {
            // 60 y 61 deben netear en cero: la variación toma el valor devuelto al proveedor y la diferencia con el costo de salida del kardex
            // va al costo de ventas (decisión B6, docs/contabilidad/decisiones-contables-2026-12-11.md).
            var returned = stock.Sum(x => x.Net);
            Add(variation, returned, $"Variación de existencias {number}");
            Add(inventoryAcc, moved, $"Salida por devolución {number}");
            Add(costOfSales, moved + returned == 0 ? 0 : -(returned + moved), $"Diferencia de costo en devolución {number}");
        }
        else if (stock.Count > 0)
        {
            // Todo el ajuste va a variación de existencias; la parte que ya se vendió corrige el costo de ventas.
            var adjustment = -sign * stock.Sum(x => x.Net);
            Add(variation, -adjustment, $"Variación de existencias {number}");
            Add(inventoryAcc, moved, $"Ajuste de valor {number}");
            Add(costOfSales, adjustment - moved, $"Costo de ventas {number}");
        }
        var document = JournalDocument.For(partnerDocType, partnerDocNumber, docType, number, r.IssueDate);
        var je = await journal.PostAsync(c, tx, new(posting, $"{text} — {partnerName}", "purchasing.note", number, jl, document), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        var id = Guid.NewGuid();
        await using (var ins = new NpgsqlCommand("""
            insert into purchasing.notes(id, invoice_id, partner_id, doc_type_code, series, doc_number, reason, description, issue_date, posting_date, taxable, exempt, unaffected, igv, total,
                                         journal_entry_id, journal_number, inventory_movement_id, inventory_number, created_by)
            values (@id, @i, @p, @t, @s, @n, @r, @desc, @d, @post, @tx, @ex, @un, @igv, @tot, @je, @jn, @mv, @mn, @by)
            """, c, tx))
        {
            ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("i", invoiceId); ins.Parameters.AddWithValue("p", partnerId); ins.Parameters.AddWithValue("t", docType);
            ins.Parameters.AddWithValue("s", series); ins.Parameters.AddWithValue("n", long.Parse(docNumber)); ins.Parameters.AddWithValue("r", r.Reason);
            ins.Parameters.AddWithValue("desc", (object?)r.Description?.Trim() ?? DBNull.Value); ins.Parameters.AddWithValue("d", r.IssueDate); ins.Parameters.AddWithValue("post", posting);
            ins.Parameters.AddWithValue("tx", taxable); ins.Parameters.AddWithValue("ex", exempt); ins.Parameters.AddWithValue("un", unaffected); ins.Parameters.AddWithValue("igv", igv);
            ins.Parameters.AddWithValue("tot", total); ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number);
            ins.Parameters.AddWithValue("mv", (object?)movement?.Id ?? DBNull.Value); ins.Parameters.AddWithValue("mn", (object?)movement?.Number ?? DBNull.Value);
            ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        foreach (var x in lines)
        {
            await using var il = new NpgsqlCommand("insert into purchasing.note_lines(note_id, line_no, quantity, net_amount) values (@n, @l, @q, @a)", c, tx);
            il.Parameters.AddWithValue("n", id); il.Parameters.AddWithValue("l", x.Line.LineNo); il.Parameters.AddWithValue("q", x.Quantity); il.Parameters.AddWithValue("a", x.Net);
            await il.ExecuteNonQueryAsync(ct);
        }
        await openItems.AdjustAsync(c, tx, new(id, invoiceId, docType, number, posting, credit ? -total : total), ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.note", "purchase_note", id.ToString(), new { number, invoice = invoiceNumber, r.Reason, total, journal = je.Entry.Number }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/purchasing/invoices/{invoiceId}/notes", (await SupplierNotesAsync(c, null, id, ct)).Single());
    }

    private static async Task<IResult> ReverseSupplierNote(Guid id, ReversePurchaseRequest r, HttpContext ctx, NpgsqlConnection c, IInventoryPosting inventory, IJournalPosting journal,
        IOpenItems openItems, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var reason = r.Reason?.Trim() ?? "";
        if (reason.Length is < 3 or > 200) return Problem(400, "Indique el motivo de la anulación (3 a 200 caracteres).");

        await using var tx = await c.BeginTransactionAsync(ct);
        Guid invoiceId, entry; Guid? movement; string number, docType; decimal total;
        await using (var q = new NpgsqlCommand("select invoice_id, journal_entry_id, inventory_movement_id, series || '-' || doc_number, doc_type_code, total, reversed_at is not null from purchasing.notes where id = @id for update", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Results.NotFound();
            if (rd.GetBoolean(6)) return Problem(409, "La nota ya está anulada.");
            invoiceId = rd.GetGuid(0); entry = rd.GetGuid(1); movement = rd.IsDBNull(2) ? null : rd.GetGuid(2); number = rd.GetString(3); docType = rd.GetString(4); total = rd.GetDecimal(5);
        }
        if (docType == "08" && await openItems.BalanceAsync(c, tx, invoiceId, ct) is { } balance && balance < total)
            return Problem(409, "Los pagos aplicados superan el saldo que quedaría sin la nota: anule primero los pagos.");

        var today = PeruTime.Today;
        var text = $"Anulación de {number}: {reason}";
        if (movement is { } m)
        {
            var back = await inventory.ReverseAsync(c, tx, m, today, text, CurrentUser.Id(ctx), ct);
            if (!back.Ok) return Problem(409, $"Inventario: {back.Error}");
        }
        var je = await journal.ReverseAsync(c, tx, entry, today, text, CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        await using (var up = new NpgsqlCommand("update purchasing.notes set reversed_at = now(), reversal_reason = @r where id = @id", c, tx))
        { up.Parameters.AddWithValue("id", id); up.Parameters.AddWithValue("r", reason); await up.ExecuteNonQueryAsync(ct); }
        await openItems.CancelAsync(c, tx, id, ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.reverse_note", "purchase_note", id.ToString(), new { number, reason }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok((await SupplierNotesAsync(c, null, id, ct)).Single());
    }
}
