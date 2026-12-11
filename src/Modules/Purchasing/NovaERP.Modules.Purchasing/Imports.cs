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
/// Nacionalización de una orden en moneda extranjera: ingresa la mercadería al costo puesto en almacén (FOB, flete, seguro y aranceles), registra la factura
/// del exterior y deja por pagar los tributos de aduana. El IGV pagado es crédito fiscal sustentado con la DAM.
/// </summary>
internal static partial class Endpoints
{
    private const string ForeignInvoiceType = "91", DamType = "50";

    private static void MapImports(RouteGroupBuilder g)
    {
        g.MapPost("/orders/{id:guid}/imports", (Guid id, ImportRequest r, HttpContext ctx, ITenantDatabase db, IParameters pars, INumberSeries numbering, IInventoryPosting inventory,
                IJournalPosting journal, IPartnerLookup partners, IOpenItems openItems, IAuditWriter audit, IExchangeRates rates, IAccountingBooks books) =>
            db.RunAsync(ctx, c => Import(id, r, ctx, c, pars, numbering, inventory, journal, partners, openItems, audit, rates, books))).RequireAuthorization(PurchasingPermissions.Bill);
        g.MapPost("/imports/{id:guid}/reverse", (Guid id, ReversePurchaseRequest r, HttpContext ctx, ITenantDatabase db, IInventoryPosting inventory, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => ReverseImport(id, r, ctx, c, inventory, journal, openItems, audit))).RequireAuthorization(PurchasingPermissions.Reverse);
    }

    private static async Task<IResult> Import(Guid orderId, ImportRequest r, HttpContext ctx, NpgsqlConnection c, IParameters pars, INumberSeries numbering, IInventoryPosting inventory,
        IJournalPosting journal, IPartnerLookup partners, IOpenItems openItems, IAuditWriter audit, IExchangeRates rates, IAccountingBooks books)
    {
        var ct = ctx.RequestAborted;
        var customs = r.CustomsCode?.Trim() ?? ""; var dam = r.DamNumber?.Trim() ?? ""; var invoiceNumber = r.InvoiceNumber?.Trim().ToUpperInvariant() ?? "";
        if (customs.Length != 3 || !customs.All(char.IsAsciiDigit)) return Problem(400, "Indique el código de aduana de 3 dígitos (tabla 11, p. ej. 118 Marítima del Callao).");
        if (dam.Length is < 1 or > 6 || !dam.All(char.IsAsciiDigit) || long.Parse(dam) == 0) return Problem(400, "Número de DAM inválido (hasta 6 dígitos).");
        if (invoiceNumber.Length is < 1 or > 20 || !invoiceNumber.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '/')) return Problem(400, "Número de la factura del exterior inválido.");
        var date = r.Date ?? PeruTime.Today;
        if (date > PeruTime.Today || date.Year < 2000) return Problem(400, "La fecha de la DAM no puede ser futura.");
        if (r.InvoiceDate > date) return Problem(400, "La factura del exterior no puede ser posterior a la DAM.");
        static bool Bad(decimal v) => v < 0 || decimal.Round(v, 2) != v;
        if (Bad(r.FreightInsurance) || Bad(r.Duties) || Bad(r.Igv) || Bad(r.Perception) || Bad(r.Insurance)) return Problem(400, "Los importes no pueden ser negativos y admiten 2 decimales.");
        if (r.Insurance > r.FreightInsurance) return Problem(400, "El seguro no puede superar el total de flete y seguro.");
        if (r.IgvPaidDate is { } paid && (paid > PeruTime.Today || paid.Year < 2000)) return Problem(400, "La fecha de pago del IGV no puede ser futura.");
        var paidToSunat = string.Equals(r.CustomsPaidTo, "sunat", StringComparison.OrdinalIgnoreCase);
        if (r.CustomsPaidTo is not null && !paidToSunat && !string.Equals(r.CustomsPaidTo, "agent", StringComparison.OrdinalIgnoreCase)) return Problem(400, "Los tributos se pagan al agente de aduana («agent») o a SUNAT («sunat»).");

        await using var tx = await c.BeginTransactionAsync(ct);
        var h = await Store.OrderAsync(c, tx, orderId, true, ct);
        if (h is null) return Results.NotFound();
        if (h.Status != PurchaseStatuses.Confirmed) return Problem(409, "Solo se importa una orden confirmada (y aprobada, si lo requería).");
        if (h.Currency == ForeignCurrencies.Local || h.PartnerDocType == "6") return Problem(409, "La importación es de una orden en moneda extranjera a un proveedor del exterior (sin RUC).");
        if (date < h.IssueDate) return Problem(400, "La DAM no puede ser anterior a la orden.");
        // El índice único impide repetir aduana, año y número de DAM; se avisa antes de llegar a él.
        await using (var dup = new NpgsqlCommand("select 1 from purchasing.imports where customs_code = @cc and extract(year from date) = @y and dam_number = @dn and reversed_at is null", c, tx))
        {
            dup.Parameters.AddWithValue("cc", customs); dup.Parameters.AddWithValue("y", (decimal)date.Year); dup.Parameters.AddWithValue("dn", long.Parse(dam));
            if (await dup.ExecuteScalarAsync(ct) is not null) return Problem(409, $"La DAM {customs}-{date.Year}-{dam} ya está registrada.");
        }
        var agent = await partners.GetAsync(c, r.CustomsPartnerId, ct);
        if (agent is null || !agent.IsActive || !agent.IsSupplier) return Problem(400, "Indique a quién se pagan los tributos (agente de aduana o SUNAT), registrado como proveedor.");
        var (rate, noRate) = await RateAsync(c, rates, h.Currency, date, ct);
        if (noRate is not null) return Problem(409, noRate);

        var stock = (await Store.LinesAsync(c, tx, orderId, ct)).Where(l => l.IsStock).ToList();
        var (selected, error) = Select(stock, r.Lines, l => l.Qty - Math.Max(l.Received, l.Billed), "importación");
        if (error is not null) return Problem(400, error);
        if (selected.Count == 0) return Problem(409, "No hay mercadería pendiente de importar.");

        var purchases = (await pars.GetAsync(c, PurchasingParameters.Purchases, date, ct))?.Value;
        var variation = (await pars.GetAsync(c, PurchasingParameters.StockVariation, date, ct))?.Value;
        var inventoryAcc = (await pars.GetAsync(c, PurchasingParameters.Inventory, date, ct))?.Value;
        var payable = (await pars.GetAsync(c, PurchasingParameters.Payable, date, ct))?.Value;
        var igvAcc = (await pars.GetAsync(c, PurchasingParameters.Igv, date, ct))?.Value;
        if (purchases is null || variation is null || inventoryAcc is null || payable is null || igvAcc is null) return Problem(409, "Faltan cuentas contables de compras. Complete la configuración de compras.");
        // Costos vinculados por concepto (decisión B2) y cuenta de los tributos de aduana (B5). Sin parámetro se usa la subcuenta de la plantilla si existe,
        // y si no la cuenta general de costos vinculados (empresas con el plan anterior).
        var costsAcc = (await pars.GetAsync(c, "purchasing.account.import_costs", date, ct))?.Value ?? (await books.IsPostingAsync(c, "609", ct) == true ? "609" : "60919");
        async Task<string> CostAccount(string key, string code) =>
            (await pars.GetAsync(c, key, date, ct))?.Value ?? (await books.IsPostingAsync(c, code, ct) == true ? code : costsAcc);
        var freightAcc = await CostAccount("purchasing.account.cost_freight", "60911");
        var insuranceAcc = await CostAccount("purchasing.account.cost_insurance", "60912");
        var dutiesAcc = await CostAccount("purchasing.account.cost_duties", "60913");
        var customsPayable = !paidToSunat ? payable
            : (await pars.GetAsync(c, "purchasing.account.customs_payable", date, ct))?.Value ?? (await books.IsPostingAsync(c, "40151", ct) == true ? "40151" : payable);
        if (r.Igv > 0) igvAcc = (await pars.GetAsync(c, "purchasing.account.igv_import", date, ct))?.Value ?? igvAcc;
        var perceptionAcc = r.Perception == 0 ? null : (await pars.GetAsync(c, "tax.account.perception", date, ct))?.Value ?? await books.ResolveAsync(c, IgvAccounts.Perception, ct);

        // Costo puesto en almacén en soles: cada línea lleva su FOB y una parte del flete, seguro y aranceles en proporción a su valor.
        var fobLines = selected.Select(s => (s.Line, s.Quantity, Fob: PurchaseAmounts.Partial(s.Line.Net, s.Line.Qty, Math.Max(s.Line.Received, s.Line.Billed), Math.Max(s.Line.ReceivedAmount, s.Line.BilledAmount), s.Quantity))).ToList();
        var fob = fobLines.Sum(l => l.Fob);
        var fobLocal = fobLines.Sum(l => ForeignCurrencies.ToLocal(l.Fob, rate));
        var freightLocal = ForeignCurrencies.ToLocal(r.FreightInsurance, rate);
        var extra = freightLocal + r.Duties;
        var landed = new List<decimal>();
        decimal assigned = 0, weight = 0;
        foreach (var l in fobLines)
        {
            var local = ForeignCurrencies.ToLocal(l.Fob, rate);
            weight += local;
            var share = PurchaseAmounts.R2(extra * weight / fobLocal) - assigned;
            assigned += share;
            landed.Add(local + share);
        }
        var total = r.FreightInsurance + fob;                                  // lo que se debe al proveedor, en su moneda
        // La deuda en soles es la suma de las partes ya convertidas: así no nacen céntimos de redondeo (decisión B11).
        var insuranceLocal = ForeignCurrencies.ToLocal(r.Insurance, rate);
        var freightOnlyLocal = freightLocal - insuranceLocal;
        var totalLocal = fobLocal + freightLocal;
        var taxes = r.Duties + r.Igv + r.Perception;                           // lo que se paga en aduana, en soles

        await numbering.EnsureAsync(c, tx, "purchasing.receipt", "RC", ct);
        var number = (await numbering.NextAsync(c, tx, "purchasing.receipt", "RC", ct)).Formatted;
        var mv = await inventory.PostAsync(c, tx, new MovementDraft("receipt", date, $"Importación DAM {customs}-{date.Year}-{dam}", "purchasing.receipt", number,
            fobLines.Select((l, i) => new MovementLineDraft(l.Line.ItemId, l.Line.WarehouseId!.Value, l.Quantity, decimal.Round(landed[i] / l.Quantity, 6, MidpointRounding.AwayFromZero), ValueDelta: landed[i])).ToList()),
            CurrentUser.Id(ctx), ct);
        if (!mv.Ok) return Problem(409, $"Inventario: {mv.Error}");
        var value = mv.Movement!.Lines.Sum(l => l.ValueDelta);

        var damNumber = $"{customs}-{date.Year}-{long.Parse(dam)}";
        var supplierDoc = JournalDocument.For(h.PartnerDocType, h.PartnerDocNumber, ForeignInvoiceType, invoiceNumber, r.InvoiceDate);
        var damDoc = JournalDocument.For(agent.DocType, agent.DocNumber, DamType, damNumber, date);
        var jl = new List<JournalLineDraft> { new(purchases, fobLocal, 0, $"Importación {damNumber}", ForeignCurrency: h.Currency, ForeignAmount: fob, Document: supplierDoc) };
        if (freightOnlyLocal > 0) jl.Add(new(freightAcc, freightOnlyLocal, 0, r.Insurance > 0 ? $"Flete {damNumber}" : $"Flete y seguro {damNumber}", Document: damDoc));
        if (insuranceLocal > 0) jl.Add(new(insuranceAcc, insuranceLocal, 0, $"Seguro {damNumber}", Document: damDoc));
        if (r.Duties > 0) jl.Add(new(dutiesAcc, r.Duties, 0, $"Derechos arancelarios {damNumber}", Document: damDoc));
        jl.Add(new(payable, 0, totalLocal, $"Por pagar {invoiceNumber} — {h.PartnerName}", ForeignCurrency: h.Currency, ForeignAmount: total, Document: supplierDoc));
        if (r.Igv > 0) jl.Add(new(igvAcc, r.Igv, 0, $"IGV de importación {damNumber}", Document: damDoc));
        if (r.Perception > 0) jl.Add(new(perceptionAcc!, r.Perception, 0, $"Percepción de importación {damNumber}", Document: damDoc));
        if (taxes > 0) jl.Add(new(customsPayable, 0, taxes, $"Tributos DAM {damNumber} — {agent.Name}", Document: damDoc));
        // Céntimos de convertir el total frente a convertir cada línea.
        var difference = jl.Sum(x => x.Debit) - jl.Sum(x => x.Credit);
        if (Math.Abs(difference) > 0.05m) return Problem(409, $"Diferencia de conversión inesperada ({difference:0.00}): revise los importes de la DAM.");
        if (difference > 0) jl.Add(new(await books.ExchangeAccountAsync(c, true, ct), 0, difference, $"Redondeo {damNumber}"));
        else if (difference < 0) jl.Add(new(await books.ExchangeAccountAsync(c, false, ct), -difference, 0, $"Redondeo {damNumber}"));
        if (value > 0) { jl.Add(new(inventoryAcc, value, 0, $"Ingreso de existencias {number}")); jl.Add(new(variation, 0, value, $"Variación de existencias {number}")); }
        var je = await journal.PostAsync(c, tx, new(date, $"Importación {damNumber} — {h.PartnerName}", "purchasing.import", damNumber, jl), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        var importId = Guid.NewGuid(); var receiptId = Guid.NewGuid(); var invoiceId = Guid.NewGuid();
        var user = (object?)CurrentUser.Id(ctx) ?? DBNull.Value;
        async Task Run(string sql, params (string Name, object Value)[] values)
        {
            await using var cmd = new NpgsqlCommand(sql, c, tx);
            foreach (var (name, v) in values) cmd.Parameters.AddWithValue(name, v);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Run("insert into purchasing.receipts(id, number, order_id, date, reference, amount, journal_entry_id, journal_number, inventory_movement_id, inventory_number, created_by, exchange_rate) values (@id, @n, @o, @d, @ref, @a, @je, @jn, @mv, @mn, @by, @xr)",
            ("id", receiptId), ("n", number), ("o", orderId), ("d", date), ("ref", $"DAM {damNumber}"), ("a", fob), ("je", je.Entry!.Id), ("jn", je.Entry.Number), ("mv", mv.Movement.Id), ("mn", mv.Movement.Number), ("by", user), ("xr", rate));
        await Run("""
            insert into purchasing.invoices(id, order_id, partner_id, partner_name, partner_doc_number, doc_type_code, series, doc_number, issue_date, due_date, posting_date,
                                            taxable, exempt, unaffected, igv, total, journal_entry_id, journal_number, created_by, currency_code, exchange_rate)
            values (@id, @o, @p, @pn, @pdn, '91', @s, @num, @d, @due, @post, 0, 0, @tot, 0, @tot, @je, @jn, @by, @cur, @xr)
            """,
            ("id", invoiceId), ("o", orderId), ("p", h.PartnerId), ("pn", h.PartnerName), ("pdn", (object?)h.PartnerDocNumber ?? DBNull.Value), ("s", invoiceNumber), ("num", long.Parse(dam)),
            ("d", r.InvoiceDate), ("due", date), ("post", date), ("tot", total), ("je", je.Entry.Id), ("jn", je.Entry.Number), ("by", user), ("cur", h.Currency), ("xr", rate));
        for (var i = 0; i < fobLines.Count; i++)
        {
            var l = fobLines[i];
            var local = ForeignCurrencies.ToLocal(l.Fob, rate);
            await Run("insert into purchasing.receipt_lines(receipt_id, line_no, quantity, amount, local_amount) values (@r, @n, @q, @a, @l)",
                ("r", receiptId), ("n", l.Line.LineNo), ("q", l.Quantity), ("a", l.Fob), ("l", local));
            await Run("insert into purchasing.invoice_lines(invoice_id, line_no, item_code, description, quantity, net_amount, affectation, local_cleared) values (@i, @n, @c, @d, @q, @a, @f, @lc)",
                ("i", invoiceId), ("n", l.Line.LineNo), ("c", l.Line.ItemCode), ("d", l.Line.Description), ("q", l.Quantity), ("a", l.Fob), ("f", l.Line.Aff), ("lc", local));
        }
        await Run("""
            insert into purchasing.imports(id, order_id, receipt_id, invoice_id, customs_code, dam_number, date, customs_partner_id, customs_partner_name, supplier_name, currency_code, exchange_rate,
                                           fob, freight_insurance, duties, igv, perception, customs_value, landed_cost, journal_number, created_by, igv_paid_date)
            values (@id, @o, @r, @i, @cc, @dn, @d, @cp, @cpn, @sn, @cur, @xr, @fob, @fi, @du, @igv, @per, @cv, @lc, @jn, @by, @ip)
            """,
            ("id", importId), ("o", orderId), ("r", receiptId), ("i", invoiceId), ("cc", customs), ("dn", long.Parse(dam)), ("d", date), ("cp", agent.Id), ("cpn", agent.Name), ("sn", h.PartnerName),
            ("cur", h.Currency), ("xr", rate), ("fob", fob), ("fi", r.FreightInsurance), ("du", r.Duties), ("igv", r.Igv), ("per", r.Perception), ("cv", fobLocal + extra), ("lc", landed.Sum()),
            ("jn", je.Entry.Number), ("by", user), ("ip", (object?)r.IgvPaidDate ?? DBNull.Value));

        await openItems.AddAsync(c, tx, new(invoiceId, OpenItemKinds.Payable, h.PartnerId, h.PartnerName, ForeignInvoiceType, invoiceNumber, r.InvoiceDate, date, total, payable,
            h.PartnerDocType, h.PartnerDocNumber, Currency: h.Currency, Rate: rate), ct);
        if (taxes > 0)
            await openItems.AddAsync(c, tx, new(importId, OpenItemKinds.Payable, agent.Id, agent.Name, DamType, damNumber, date, date, taxes, customsPayable, agent.DocType, agent.DocNumber), ct);
        await Store.RefreshStatusAsync(c, tx, h, ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.import", "purchase_import", importId.ToString(), new { dam = damNumber, order = h.Number, landed = landed.Sum(), journal = je.Entry.Number }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/purchasing/orders/{orderId}", await Store.OrderDtoAsync(c, orderId, ct));
    }

    private static async Task<IResult> ReverseImport(Guid id, ReversePurchaseRequest r, HttpContext ctx, NpgsqlConnection c, IInventoryPosting inventory, IJournalPosting journal, IOpenItems openItems, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var reason = r.Reason?.Trim() ?? "";
        if (reason.Length is < 3 or > 200) return Problem(400, "Indique el motivo de la anulación (3 a 200 caracteres).");

        await using var tx = await c.BeginTransactionAsync(ct);
        Guid orderId, receiptId, invoiceId, movement, entry; bool reversed;
        await using (var q = new NpgsqlCommand("select m.order_id, m.receipt_id, m.invoice_id, rc.inventory_movement_id, rc.journal_entry_id, m.reversed_at is not null from purchasing.imports m join purchasing.receipts rc on rc.id = m.receipt_id where m.id = @id for update of m", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Results.NotFound();
            orderId = rd.GetGuid(0); receiptId = rd.GetGuid(1); invoiceId = rd.GetGuid(2); movement = rd.GetGuid(3); entry = rd.GetGuid(4); reversed = rd.GetBoolean(5);
        }
        var h = (await Store.OrderAsync(c, tx, orderId, true, ct))!;
        if (reversed) return Problem(409, "La importación ya está anulada.");
        if (await openItems.AppliedAsync(c, tx, invoiceId, ct) != 0 || await openItems.AppliedAsync(c, tx, id, ct) != 0) return Problem(409, "La importación tiene pagos aplicados: anule primero los pagos.");
        await using (var q = new NpgsqlCommand("select exists(select 1 from purchasing.freight_allocations a join purchasing.expenses e on e.id = a.expense_id where a.receipt_id = @id and e.reversed_at is null)", c, tx))
        {
            q.Parameters.AddWithValue("id", receiptId);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "La importación tiene flete cargado a su costo: anule primero ese gasto.");
        }

        var today = PeruTime.Today;
        var text = $"Anulación de importación: {reason}";
        var mv = await inventory.ReverseAsync(c, tx, movement, today, text, CurrentUser.Id(ctx), ct);
        if (!mv.Ok) return Problem(409, $"Inventario: {mv.Error}");
        var je = await journal.ReverseAsync(c, tx, entry, today, text, CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        foreach (var (table, key) in new[] { ("receipts", receiptId), ("invoices", invoiceId), ("imports", id) })
        {
            await using var up = new NpgsqlCommand($"update purchasing.{table} set reversed_at = now(), reversal_reason = @r where id = @id", c, tx);
            up.Parameters.AddWithValue("id", key); up.Parameters.AddWithValue("r", reason);
            await up.ExecuteNonQueryAsync(ct);
        }
        await openItems.CancelAsync(c, tx, invoiceId, ct);
        await openItems.CancelAsync(c, tx, id, ct);
        if (h.Status != PurchaseStatuses.Cancelled) await Store.RefreshStatusAsync(c, tx, h, ct);
        await audit.WriteAsync(c, tx, ctx, "purchasing.reverse_import", "purchase_import", id.ToString(), new { reason }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await Store.OrderDtoAsync(c, orderId, ct));
    }
}
