using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Treasury;

internal static partial class Endpoints
{
    private const string RetentionSeries = "R001", PerceptionSeries = "P001";

    [GeneratedRegex(@"^(E001|EB01|[FPBR][A-Z0-9]{3}|[0-9]{4})-(?!0+$)[0-9]{1,8}$")] private static partial Regex RelatedNumber();

    private sealed record RegimeDocument(string DocType, string Number, DateOnly IssueDate, DateOnly DueDate, decimal Total, bool Detraction, bool Withholding,
        bool Perceived, string? PartyDocType, string? PartyDocNumber, string PartnerName, int PreviousPayments);

    private static async Task<(decimal Rate, decimal Threshold)> RetentionTermsAsync(NpgsqlConnection c, IParameters pars, DateOnly date, CancellationToken ct)
    {
        async Task<decimal> Number(string key, decimal fallback) =>
            await pars.GetAsync(c, key, date, ct) is { } p && decimal.TryParse(p.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : fallback;
        return (await Number(TreasuryParameters.RetentionRate, TreasuryParameters.DefaultRetentionRate),
                await Number(TreasuryParameters.RetentionThreshold, TreasuryParameters.DefaultRetentionThreshold));
    }

    private static async Task<Dictionary<Guid, RegimeDocument>> RegimeDocumentsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid[] ids, CancellationToken ct)
    {
        var documents = new Dictionary<Guid, RegimeDocument>();   // Total incluye las notas
        await using var q = new NpgsqlCommand("""
            select i.id, i.doc_type, i.number, i.issue_date, i.due_date, b.amount + b.adjusted, i.detraction_amount > 0, i.withholding_rate > 0, i.perception_amount > 0,
                   i.party_doc_type, i.party_doc_number, i.partner_name,
                   (select count(*)::int from treasury.applications x join treasury.payments h on h.id = x.payment_id where x.open_item_id = i.id and h.reversed_at is null)
            from treasury.open_items i join treasury.balances b on b.id = i.id where i.id = any(@ids)
            """, c, tx);
        q.Parameters.AddWithValue("ids", ids);
        await using var r = await q.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            documents[r.GetGuid(0)] = new(r.GetString(1), r.GetString(2), r.GetFieldValue<DateOnly>(3), r.GetFieldValue<DateOnly>(4), r.GetDecimal(5), r.GetBoolean(6), r.GetBoolean(7),
                r.GetBoolean(8), r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10), r.GetString(11), r.GetInt32(12));
        return documents;
    }

    /// <summary>
    /// Reglas de retención y percepción del IGV (docs/adr/0018-retenciones-percepciones.md). El sistema no sabe si la operación está
    /// exonerada: eso lo decide quien registra el pago. Las exclusiones por contribuyente salen de los padrones cargados.
    /// </summary>
    private static async Task<string?> CheckIgvRegimesAsync(NpgsqlConnection c, NpgsqlTransaction tx, IParameters pars, ITaxRegistry registry,
        IReadOnlyList<PaymentLineInput> lines, Dictionary<Guid, RegimeDocument> documents, string kind, string method, DateOnly date, CancellationToken ct)
    {
        var (rate, threshold) = await RetentionTermsAsync(c, pars, date, ct);
        var payable = kind == OpenItemKinds.Payable;
        var retentionAgent = await pars.IsAsync(c, TaxAgentParameters.RetentionAgent, date, ct);
        var perceptionAgent = await pars.IsAsync(c, TaxAgentParameters.PerceptionAgent, date, ct);
        var partner = documents.Values.First();
        var listed = await registry.KindsAsync(c, partner.PartyDocNumber, date, ct);
        // No se retiene solo si el pago y la suma de los comprobantes involucrados (con sus notas) no superan el mínimo.
        var belowMinimum = lines.Sum(l => l.Amount) <= threshold && documents.Values.Sum(d => d.Total) <= threshold;
        string Money(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        foreach (var l in lines.Where(l => l.Retention > 0 || l.Perception > 0))
        {
            var d = documents[l.OpenItemId];
            if (d.DocType != "01") return $"{d.Number}: la retención y la percepción del IGV solo se registran sobre facturas.";
            if (d.Detraction) return $"{d.Number} está sujeta a detracción: no lleva retención ni percepción.";
            if (d.Withholding) return $"{d.Number} ya tiene retención de renta.";
            // Lo que la empresa emite (retiene al pagar, percibe al cobrar) viaja a SUNAT con el número del comprobante relacionado.
            var issues = l.Retention > 0 ? payable : !payable;
            if (issues && !RelatedNumber().IsMatch(d.Number)) return $"{d.Number}: el número no tiene el formato de comprobante (serie-correlativo, p. ej. F001-25).";
            if (l.Retention > 0)
            {
                if (payable)
                {
                    if (!retentionAgent) return $"La empresa no está registrada como agente de retención (parámetro {TaxAgentParameters.RetentionAgent}).";
                    if (d.PartyDocType != "6") return $"{d.Number}: la retención exige un proveedor con RUC.";
                    if (listed.Contains(TaxRegistryKinds.GoodTaxpayer) || listed.Contains(TaxRegistryKinds.RetentionAgent) || listed.Contains(TaxRegistryKinds.PerceptionAgent))
                        return "El proveedor está excluido de la retención según los padrones cargados (buen contribuyente o agente de retención o percepción).";
                }
                else if (string.IsNullOrWhiteSpace(l.Certificate)) return $"{d.Number}: indique el número del comprobante de retención del cliente.";
                if (belowMinimum) return $"{d.Number}: no se retiene cuando el pago y los comprobantes no superan {Money(threshold)}.";
                var expected = decimal.Round(l.Amount * rate, 2, MidpointRounding.AwayFromZero);
                if (Math.Abs(l.Retention - expected) > 0.05m) return $"{d.Number}: la retención del importe indicado es {Money(expected)}.";
            }
            if (l.Perception > 0)
            {
                if (payable)
                {
                    // La tasa la fija el proveedor: solo se descarta lo que no puede ser una percepción.
                    if (l.Perception > decimal.Round(l.Amount * 0.1m, 2)) return $"{d.Number}: la percepción no puede superar el 10 % del importe.";
                    if (string.IsNullOrWhiteSpace(l.Certificate)) return $"{d.Number}: indique el número del comprobante de percepción del proveedor.";
                    continue;
                }
                if (!perceptionAgent) return $"La empresa no está registrada como agente de percepción (parámetro {TaxAgentParameters.PerceptionAgent}).";
                if (listed.Contains(TaxRegistryKinds.RetentionAgent) || listed.Contains(TaxRegistryKinds.PerceptionExempt)) return "El cliente está excluido de la percepción según los padrones cargados.";
                if (d.Perceived) return $"{d.Number} ya incluye la percepción en el comprobante.";
                if (d.DueDate <= d.IssueDate) return $"{d.Number} es una venta al contado: la percepción va en el comprobante de venta, no al cobrar.";
                if (PerceptionRegimes.Find(l.PerceptionRegime ?? "01") is not { } regime) return "Régimen de percepción desconocido.";
                var due = decimal.Round(l.Amount * regime.Rate, 2, MidpointRounding.AwayFromZero);
                if (Math.Abs(l.Perception - due) > 0.05m) return $"{d.Number}: la percepción del importe indicado es {Money(due)}.";
            }
        }
        // Agente de retención: en cada pago a una factura de más de S/ 700 de un proveedor con RUC debe retener, salvo que quien paga
        // indique que la operación no está sujeta (el sistema no sabe si es exonerada; ver ADR 0018, revisión contable A2).
        if (payable && retentionAgent && method != "detraction" && !belowMinimum
            && !(listed.Contains(TaxRegistryKinds.GoodTaxpayer) || listed.Contains(TaxRegistryKinds.RetentionAgent) || listed.Contains(TaxRegistryKinds.PerceptionAgent)))
            foreach (var l in lines.Where(l => l.Amount > 0 && l.Retention == 0 && l.Perception == 0 && !l.NoRetention))
            {
                var d = documents[l.OpenItemId];
                if (d.DocType != "01" || d.PartyDocType != "6" || d.Detraction || d.Withholding) continue;
                return $"{d.Number}: la empresa es agente de retención y debe retener {Money(decimal.Round(l.Amount * rate, 2, MidpointRounding.AwayFromZero))} ({rate:P0}) en este pago; "
                     + "indique la retención o marque «Sin retención» si la operación no está sujeta (p. ej. exonerada).";
            }
        if (!payable && lines.Where(l => l.Perception > 0).Select(l => l.PerceptionRegime ?? "01").Distinct().Count() > 1)
            return "Un comprobante de percepción usa un solo régimen: registre por separado los cobros de otro régimen.";
        return null;
    }

    /// <summary>Comprobante que la empresa emite por este movimiento; null si no le corresponde emitir ninguno.</summary>
    private static async Task<WithholdingRequest?> ElectronicRequestAsync(NpgsqlConnection c, NpgsqlTransaction tx, IParameters pars, INumberSeries numbering,
        IReadOnlyList<PaymentLineInput> lines, Dictionary<Guid, RegimeDocument> documents, string kind, DateOnly date, CancellationToken ct)
    {
        var retention = kind == OpenItemKinds.Payable;
        var own = lines.Where(l => retention ? l.Retention > 0 : l.Perception > 0).ToList();
        if (own.Count == 0) return null;
        var (series, type, docType) = retention
            ? (RetentionSeries, "einvoicing.retention", WithholdingDocTypes.Retention)
            : (PerceptionSeries, "einvoicing.perception", WithholdingDocTypes.Perception);
        await numbering.EnsureAsync(c, tx, type, series, ct);
        var number = (await numbering.NextAsync(c, tx, type, series, ct)).Number;
        var partner = documents[own[0].OpenItemId];
        var regime = retention ? "01" : own[0].PerceptionRegime ?? "01";
        var rate = retention ? (await RetentionTermsAsync(c, pars, date, ct)).Rate : PerceptionRegimes.Find(regime)!.Rate;
        return new(docType, series, number, date, TimeOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)),
            new(partner.PartyDocType ?? "0", partner.PartyDocNumber ?? "-", partner.PartnerName), regime, rate,
            own.Select(l =>
            {
                var d = documents[l.OpenItemId];
                return new WithholdingLine(d.DocType, d.Number, d.IssueDate, d.Total, d.PreviousPayments + 1, l.Amount, retention ? l.Retention : l.Perception);
            }).ToList());
    }

    private static void MapIgvRegimes(RouteGroupBuilder g)
    {
        g.MapGet("/regimes", (HttpContext ctx, ITenantDatabase db, IParameters pars) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var (rate, threshold) = await RetentionTermsAsync(c, pars, PeruTime.Today, ct);
                return Results.Ok(new IgvRegimeStatus(await pars.IsAsync(c, TaxAgentParameters.RetentionAgent, PeruTime.Today, ct),
                    await pars.IsAsync(c, TaxAgentParameters.PerceptionAgent, PeruTime.Today, ct), rate, threshold));
            })).RequireAuthorization(TreasuryPermissions.Read);

        g.MapPost("/import-perceptions", (ImportPerceptionRequest r, HttpContext ctx, ITenantDatabase db, INumberSeries numbering, IJournalPosting journal, IAuditWriter audit, IParameters pars, IAccountingBooks books, IImportRegistry imports) =>
            db.RunAsync(ctx, c => ImportPerceptionAsync(r, ctx, c, numbering, journal, audit, pars, books, imports))).RequireAuthorization(TreasuryPermissions.Pay);
    }

    private static async Task<IResult> ImportPerceptionAsync(ImportPerceptionRequest r, HttpContext ctx, NpgsqlConnection c, INumberSeries numbering, IJournalPosting journal,
        IAuditWriter audit, IParameters pars, IAccountingBooks books, IImportRegistry imports)
    {
        var ct = ctx.RequestAborted;
        var dam = r.DamNumber?.Trim() ?? "";
        if (dam.Length is < 3 or > 40) return Problem(400, "Indique el número de la DAM (3 a 40 caracteres).");
        if (r.Amount <= 0 || decimal.Round(r.Amount, 2) != r.Amount) return Problem(400, "El importe debe ser mayor que cero y tener hasta 2 decimales.");
        var date = r.Date ?? PeruTime.Today;
        if (date > PeruTime.Today || date.Year < 2000) return Problem(400, "La fecha no puede ser futura.");
        // Una DAM registrada en Compras ya lleva su percepción en la deuda de aduana: se paga desde Pagos, no aquí (evita contarla dos veces).
        if (await imports.HasPerceptionAsync(c, dam, ct))
            return Problem(409, $"La DAM {dam} ya está registrada en Compras con su percepción: pague la deuda de aduana desde Pagos en lugar de registrarla de nuevo.");

        await using var tx = await c.BeginTransactionAsync(ct);
        string ledger;
        await using (var q = new NpgsqlCommand("select ledger_code from treasury.accounts where id = @id and is_active and currency_code = 'PEN'", c, tx))
        {
            q.Parameters.AddWithValue("id", r.AccountId);
            if (await q.ExecuteScalarAsync(ct) is not string code) return Problem(400, "La cuenta de caja o banco no existe o está inactiva.");
            ledger = code;
        }
        var perceptionAccount = (await pars.GetAsync(c, TreasuryParameters.PerceptionAccount, date, ct))?.Value ?? await books.ResolveAsync(c, IgvAccounts.Perception, ct);
        await numbering.EnsureAsync(c, tx, "treasury.payment", "PG", ct);
        var number = (await numbering.NextAsync(c, tx, "treasury.payment", "PG", ct)).Formatted;
        var text = $"Percepción de importación, DAM {dam}";
        var je = await journal.PostAsync(c, tx, new(date, $"Pago {number} — {text}", "treasury.payment", number,
            [new(perceptionAccount, r.Amount, 0, text), new(ledger, 0, r.Amount, $"Pago {number}")]), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        var id = Guid.NewGuid();
        await using (var ins = new NpgsqlCommand("""
            insert into treasury.payments(id, number, kind, flow, date, partner_id, partner_name, account_id, method, reference, amount, journal_entry_id, journal_number, created_by)
            values (@id, @n, 'payable', 'out', @d, @p, 'SUNAT — percepción de importación', @a, 'other', @ref, @am, @je, @jn, @by)
            """, c, tx))
        {
            ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("n", number); ins.Parameters.AddWithValue("d", date); ins.Parameters.AddWithValue("p", Guid.Empty);
            ins.Parameters.AddWithValue("a", r.AccountId); ins.Parameters.AddWithValue("ref", "DAM " + dam); ins.Parameters.AddWithValue("am", r.Amount);
            ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number); ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await audit.WriteAsync(c, tx, ctx, "treasury.import_perception", "treasury_payment", id.ToString(), new { number, dam, r.Amount }, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/treasury/payments/{id}", await PaymentAsync(c, id, ct));
    }
}

/// <summary>Cuando se acepta el resumen de reversiones de una retención o percepción, se revierte el cobro o pago que la originó.</summary>
internal sealed class TreasuryVoidingListener(IJournalPosting journal) : IVoidingListener
{
    public Task OnVoidRejectedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default) => Task.CompletedTask;
    public Task OnRejectedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default) => Task.CompletedTask;

    public async Task<string?> OnVoidedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, string reason, Guid? userId, CancellationToken ct = default)
    {
        Guid entry; string number; bool reversed, reconciled;
        await using (var q = new NpgsqlCommand("select journal_entry_id, number, reversed_at is not null, reconciled_on is not null from treasury.payments where id = @id for update", c, tx))
        {
            q.Parameters.AddWithValue("id", sourceId);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;                                  // no es un cobro ni un pago
            entry = r.GetGuid(0); number = r.GetString(1); reversed = r.GetBoolean(2); reconciled = r.GetBoolean(3);
        }
        if (reversed) return null;
        if (reconciled) return $"El movimiento {number} está conciliado: quite la conciliación y vuelva a procesar la reversión.";
        var je = await journal.ReverseAsync(c, tx, entry, PeruTime.Today, $"Reversa de {number}: {reason}", userId, ct);
        if (!je.Ok) return $"Contabilidad: {je.Error}";
        await using var up = new NpgsqlCommand("update treasury.payments set reversed_at = now(), reversal_reason = @r where id = @id", c, tx);
        up.Parameters.AddWithValue("id", sourceId); up.Parameters.AddWithValue("r", reason);
        await up.ExecuteNonQueryAsync(ct);
        return null;
    }
}
