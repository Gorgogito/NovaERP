using Microsoft.AspNetCore.Http;
using NovaERP.BuildingBlocks.Persistence;
using Npgsql;
using NovaERP.Modules.Purchasing.Contracts;

namespace NovaERP.Modules.Purchasing;

internal sealed record OrderRow(Guid Id, string Number, string Status, Guid PartnerId, string PartnerName, string PartnerDocType, string? PartnerDocNumber,
    DateOnly IssueDate, DateOnly? ExpectedDate, string? Notes, decimal Taxable, decimal Exempt, decimal Unaffected, decimal Igv, decimal Total, Guid? ApprovalRequestId, string Currency = "PEN");

/// <summary>Línea de la orden con lo ya recibido y facturado (sin contar documentos revertidos).</summary>
internal sealed record OrderLineRow(int LineNo, Guid ItemId, string ItemCode, string Description, string Uom, Guid? WarehouseId, string Kind, decimal Qty, decimal Price,
    decimal Disc, string Aff, decimal Net, decimal Received, decimal ReceivedAmount, decimal Billed, decimal BilledAmount, decimal ReceivedLocal, decimal BilledLocal)
{
    public bool IsStock => Kind == "inventory";
    /// <summary>Lo que puede facturarse ahora: los bienes, solo lo recibido; los servicios, lo pedido.</summary>
    public decimal Billable => (IsStock ? Received : Qty) - Billed;
}

internal static class Store
{
    private static string? S(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateOnly D(NpgsqlDataReader r, int i) => r.GetFieldValue<DateOnly>(i);

    public static async Task<OrderRow?> OrderAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid id, bool forUpdate, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"""
            select id, number, status, partner_id, partner_name, partner_doc_type, partner_doc_number, issue_date, expected_date, notes, taxable, exempt, unaffected, igv, total, approval_request_id, currency_code
            from purchasing.orders where id = @id{(forUpdate ? " for update" : "")}
            """, c, tx);
        cmd.Parameters.AddWithValue("id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetGuid(3), r.GetString(4), r.GetString(5), S(r, 6), D(r, 7), r.IsDBNull(8) ? null : D(r, 8), S(r, 9),
                r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13), r.GetDecimal(14), r.IsDBNull(15) ? null : r.GetGuid(15), r.GetString(16))
            : null;
    }

    public static async Task<IReadOnlyList<OrderLineRow>> LinesAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid orderId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            select l.line_no, l.item_id, l.item_code, l.description, l.uom_code, l.warehouse_id, l.kind, l.quantity, l.unit_price, l.discount_pct, l.affectation, l.net_amount,
                   coalesce(r.q, 0), coalesce(r.a, 0), coalesce(i.q, 0), coalesce(i.a, 0), coalesce(r.l, 0), coalesce(i.l, 0)
            from purchasing.order_lines l
            left join lateral (select sum(x.quantity) q, sum(x.amount) a, sum(coalesce(x.local_amount, x.amount)) l from purchasing.receipt_lines x join purchasing.receipts h on h.id = x.receipt_id
                               where h.order_id = l.order_id and h.reversed_at is null and x.line_no = l.line_no) r on true
            left join lateral (select sum(x.quantity) q, sum(x.net_amount) a, sum(coalesce(x.local_cleared, x.net_amount)) l from purchasing.invoice_lines x join purchasing.invoices h on h.id = x.invoice_id
                               where h.order_id = l.order_id and h.reversed_at is null and x.line_no = l.line_no) i on true
            where l.order_id = @id order by l.line_no
            """, c, tx);
        cmd.Parameters.AddWithValue("id", orderId);
        var list = new List<OrderLineRow>();
        await using var r2 = await cmd.ExecuteReaderAsync(ct);
        while (await r2.ReadAsync(ct))
            list.Add(new(r2.GetInt32(0), r2.GetGuid(1), r2.GetString(2), r2.GetString(3), r2.GetString(4), r2.IsDBNull(5) ? null : r2.GetGuid(5), r2.GetString(6), r2.GetDecimal(7),
                r2.GetDecimal(8), r2.GetDecimal(9), r2.GetString(10), r2.GetDecimal(11), r2.GetDecimal(12), r2.GetDecimal(13), r2.GetDecimal(14), r2.GetDecimal(15), r2.GetDecimal(16), r2.GetDecimal(17)));
        return list;
    }

    public static async Task SetStatusAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, string status, Guid? approvalRequestId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("update purchasing.orders set status = @s, approval_request_id = @a where id = @id", c, tx);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("s", status); cmd.Parameters.AddWithValue("a", (object?)approvalRequestId ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Cierra la orden cuando todo quedó recibido y facturado; la reabre si una reversa lo deshace.</summary>
    public static async Task RefreshStatusAsync(NpgsqlConnection c, NpgsqlTransaction tx, OrderRow order, CancellationToken ct)
    {
        var lines = await LinesAsync(c, tx, order.Id, ct);
        var done = lines.All(l => l.Billed >= l.Qty && (!l.IsStock || l.Received >= l.Qty));
        await SetStatusAsync(c, tx, order.Id, done ? PurchaseStatuses.Closed : PurchaseStatuses.Confirmed, order.ApprovalRequestId, ct);
    }

    private const string InvoiceColumns = """
        id, doc_type_code, series || '-' || doc_number, partner_id, partner_name, issue_date, due_date, total, reversed_at is not null, is_advance,
        exists (select 1 from purchasing.advance_applications a join purchasing.invoices f on f.id = a.invoice_id where a.advance_invoice_id = invoices.id and f.reversed_at is null), currency_code
        """;

    private static PurchaseInvoiceSummary ReadInvoice(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetGuid(3), r.GetString(4), D(r, 5), D(r, 6), r.GetDecimal(7), r.GetBoolean(8), r.GetBoolean(9), r.GetBoolean(10), r.GetString(11));

    /// <summary>Facturas de una orden, las más recientes primero.</summary>
    public static async Task<IReadOnlyList<PurchaseInvoiceSummary>> InvoicesAsync(NpgsqlConnection c, Guid orderId, int take, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"select {InvoiceColumns} from purchasing.invoices where order_id = @o order by created_at desc limit @n", c);
        cmd.Parameters.AddWithValue("o", orderId); cmd.Parameters.AddWithValue("n", take);
        var list = new List<PurchaseInvoiceSummary>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadInvoice(r));
        return list;
    }

    public static async Task<IReadOnlyList<PurchaseInvoiceSummary>> InvoicePageAsync(NpgsqlConnection c, HttpResponse response, ListPage page, CancellationToken ct) =>
        await page.ReadAsync(c, response, InvoiceColumns, "from purchasing.invoices where true",
            ["series || '-' || doc_number", "partner_name", "partner_doc_number", "to_char(issue_date, 'DD/MM/YYYY')", "total::text"],
            new Dictionary<string, string>
            {
                ["number"] = "series || '-' || doc_number", ["type"] = "doc_type_code", ["partner"] = "partner_name", ["date"] = "issue_date",
                ["due"] = "due_date", ["status"] = "reversed_at is not null", ["total"] = "total",
            },
            "created_at desc", "id", null, ReadInvoice, ct);

    public static async Task<PurchaseOrderDto?> OrderDtoAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        var h = await OrderAsync(c, null, id, false, ct);
        if (h is null) return null;
        var lines = await LinesAsync(c, null, id, ct);
        var receipts = new List<ReceiptSummary>();
        await using (var cmd = new NpgsqlCommand("select id, number, date, reference, amount, reversed_at is not null, journal_number, inventory_number from purchasing.receipts where order_id = @id order by created_at", c))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) receipts.Add(new(r.GetGuid(0), r.GetString(1), D(r, 2), S(r, 3), r.GetDecimal(4), r.GetBoolean(5), r.GetString(6), r.GetString(7)));
        }
        var imports = new List<ImportSummary>();
        await using (var cmd = new NpgsqlCommand("select id, customs_code, dam_number, date, landed_cost, duties + igv + perception, reversed_at is not null, igv, customs_value, igv_paid_date from purchasing.imports where order_id = @id order by created_at", c))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) {
                // El IGV de la DAM se digita: si se aparta de 18 % del valor en aduana más derechos se avisa, sin bloquear (revisión contable A3).
                var expected = decimal.Round(r.GetDecimal(8) * 0.18m, 2, MidpointRounding.AwayFromZero);
                var warning = Math.Abs(r.GetDecimal(7) - expected) > 1m
                    ? $"El IGV digitado ({r.GetDecimal(7):0.00}) difiere del 18 % del valor en aduana con derechos ({expected:0.00}): revise la DAM."
                    : null;
                if (!r.IsDBNull(9) && r.GetFieldValue<DateOnly>(9) is var paid && (paid.Year, paid.Month) != (D(r, 3).Year, D(r, 3).Month))
                    warning = (warning is null ? "" : warning + " ") + $"El IGV se pagó el {paid:dd/MM/yyyy}: el crédito fiscal y el registro de compras van en ese mes, no en el de la DAM.";
                imports.Add(new(r.GetGuid(0), $"{r.GetString(1)}-{D(r, 3).Year}-{r.GetInt64(2)}", D(r, 3), r.GetDecimal(4), r.GetDecimal(5), r.GetBoolean(6), warning));
            }
        }
        return new(h.Id, h.Number, h.Status, h.PartnerId, h.PartnerName, h.PartnerDocType, h.PartnerDocNumber, h.IssueDate, h.ExpectedDate, h.Notes,
            h.Taxable, h.Exempt, h.Unaffected, h.Igv, h.Total, h.ApprovalRequestId,
            lines.Select(l => new PurchaseOrderLineDto(l.LineNo, l.ItemId, l.ItemCode, l.Description, l.Uom, l.WarehouseId, l.Kind, l.Qty, l.Price, l.Disc, l.Aff, l.Net, l.Received, l.Billed)).ToList(),
            receipts, await InvoicesAsync(c, id, 200, ct), h.Currency, imports);
    }

    public static async Task<PurchaseInvoiceDto?> InvoiceDtoAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        var lines = new List<PurchaseInvoiceLineDto>();
        await using (var q = new NpgsqlCommand("select line_no, item_code, description, quantity, net_amount, affectation from purchasing.invoice_lines where invoice_id = @id order by line_no", c))
        {
            q.Parameters.AddWithValue("id", id);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) lines.Add(new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4), r.GetString(5)));
        }
        await using var cmd = new NpgsqlCommand("""
            select i.id, i.order_id, o.number, i.doc_type_code, i.series || '-' || i.doc_number, i.partner_id, i.partner_name, i.partner_doc_number, i.issue_date, i.due_date, i.posting_date,
                   i.taxable, i.exempt, i.unaffected, i.igv, i.total, i.journal_number, i.reversed_at is not null, i.is_advance, i.advance_total, i.currency_code, i.exchange_rate
            from purchasing.invoices i join purchasing.orders o on o.id = i.order_id where i.id = @id
            """, c);
        cmd.Parameters.AddWithValue("id", id);
        await using var h = await cmd.ExecuteReaderAsync(ct);
        return await h.ReadAsync(ct)
            ? new(h.GetGuid(0), h.GetGuid(1), h.GetString(2), h.GetString(3), h.GetString(4), h.GetGuid(5), h.GetString(6), S(h, 7), D(h, 8), D(h, 9), D(h, 10),
                h.GetDecimal(11), h.GetDecimal(12), h.GetDecimal(13), h.GetDecimal(14), h.GetDecimal(15), h.GetString(16), h.GetBoolean(17), lines, h.GetBoolean(18), h.GetDecimal(19), h.GetString(20), h.GetDecimal(21))
            : null;
    }
}
