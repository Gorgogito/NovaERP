using Microsoft.AspNetCore.Http;
using NovaERP.BuildingBlocks.Persistence;
using Npgsql;
using NovaERP.Modules.Sales.Contracts;

namespace NovaERP.Modules.Sales;

internal sealed record LineRow(int LineNo, Guid ItemId, string ItemCode, string Description, string Uom, Guid? WarehouseId, string Kind, decimal Qty, decimal Price, decimal Disc, string Aff, decimal Net);
internal sealed record HeaderRow(Guid Id, string Number, string DocType, string Status, Guid PartnerId, string PartnerName, string PartnerDocType, string? PartnerDocNumber,
    DateOnly IssueDate, DateOnly? ValidUntil, string? Notes, Guid? QuotationId, Totals Totals, decimal IgvRate, Guid? ApprovalRequestId, Guid? CreatedBy, string Currency = "PEN");

internal static class Store
{
    private static string? S(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private const string HCols = "id, number, doc_type, status, partner_id, partner_name, partner_doc_type, partner_doc_number, issue_date, valid_until, notes, quotation_id, taxable, exempt, unaffected, igv, igv_rate, total, approval_request_id, created_by, currency_code";

    private static HeaderRow ReadHeader(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetGuid(4), r.GetString(5), r.GetString(6), S(r, 7),
        DateOnly.FromDateTime(r.GetDateTime(8)), r.IsDBNull(9) ? null : DateOnly.FromDateTime(r.GetDateTime(9)), S(r, 10), r.IsDBNull(11) ? null : r.GetGuid(11),
        new Totals([], r.GetDecimal(12), r.GetDecimal(13), r.GetDecimal(14), r.GetDecimal(15), r.GetDecimal(17)), r.GetDecimal(16), r.IsDBNull(18) ? null : r.GetGuid(18), r.IsDBNull(19) ? null : r.GetGuid(19), r.GetString(20));

    public static async Task<HeaderRow?> HeaderAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid id, bool forUpdate, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"select {HCols} from sales.orders where id = @id{(forUpdate ? " for update" : "")}", c, tx);
        cmd.Parameters.AddWithValue("id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadHeader(r) : null;
    }

    public static async Task<IReadOnlyList<LineRow>> LinesAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid orderId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("select line_no, item_id, item_code, description, uom_code, warehouse_id, kind, quantity, unit_price, discount_pct, affectation, net_amount from sales.order_lines where order_id = @id order by line_no", c, tx);
        cmd.Parameters.AddWithValue("id", orderId);
        var l = new List<LineRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) l.Add(new(r.GetInt32(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetGuid(5), r.GetString(6), r.GetDecimal(7), r.GetDecimal(8), r.GetDecimal(9), r.GetString(10), r.GetDecimal(11)));
        return l;
    }

    public static async Task<OrderDto?> DetailAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid id, CancellationToken ct)
    {
        var h = await HeaderAsync(c, tx, id, false, ct);
        if (h is null) return null;
        var lines = await LinesAsync(c, tx, id, ct);
        Guid? invoiceId;
        await using (var q = new NpgsqlCommand("select id from sales.invoices where order_id = @id and not is_advance order by created_at desc limit 1", c, tx)) { q.Parameters.AddWithValue("id", id); invoiceId = (Guid?)await q.ExecuteScalarAsync(ct); }
        return new(h.Id, h.Number, h.DocType, h.Status, h.PartnerId, h.PartnerName, h.PartnerDocType, h.PartnerDocNumber, h.IssueDate, h.ValidUntil, h.Notes, h.QuotationId,
            h.Totals.Taxable, h.Totals.Exempt, h.Totals.Unaffected, h.Totals.Igv, h.IgvRate, h.Totals.Total, h.ApprovalRequestId, invoiceId,
            lines.Select(x => new OrderLineDto(x.LineNo, x.ItemId, x.ItemCode, x.Description, x.Uom, x.WarehouseId, x.Kind, x.Qty, x.Price, x.Disc, x.Aff, x.Net)).ToList(),
            await Advances.SummariesAsync(c, tx, id, ct), h.Currency);
    }

    public static async Task<IReadOnlyList<OrderSummary>> ListAsync(NpgsqlConnection c, HttpResponse response, ListPage page, string? docType, string? status, CancellationToken ct) =>
        await page.ReadAsync(c, response, "id, number, doc_type, status, partner_name, issue_date, total, currency_code",
            "from sales.orders where (@t::text is null or doc_type = @t::text) and (@s::text is null or status = @s::text)",
            ["number", "partner_name", "partner_doc_number", "to_char(issue_date, 'DD/MM/YYYY')", "total::text"],
            new Dictionary<string, string> { ["number"] = "number", ["type"] = "doc_type", ["partner"] = "partner_name", ["date"] = "issue_date", ["status"] = "status", ["total"] = "total" },
            "created_at desc", "id",
            p => { p.AddWithValue("t", (object?)docType ?? DBNull.Value); p.AddWithValue("s", (object?)status ?? DBNull.Value); },
            r => new OrderSummary(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), DateOnly.FromDateTime(r.GetDateTime(5)), r.GetDecimal(6), r.GetString(7)), ct);

    public static async Task InsertHeaderAsync(NpgsqlConnection c, NpgsqlTransaction tx, HeaderRow h, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            insert into sales.orders(id, number, doc_type, status, partner_id, partner_name, partner_doc_type, partner_doc_number, issue_date, valid_until, notes, quotation_id,
                                     taxable, exempt, unaffected, igv, igv_rate, total, created_by, currency_code)
            values (@id, @num, @dt, @st, @p, @pn, @pdt, @pdn, @d, @v, @no, @q, @tx, @ex, @un, @igv, @rate, @tot, @by, @cur)
            """, c, tx);
        Bind(cmd, h);
        cmd.Parameters.AddWithValue("num", h.Number); cmd.Parameters.AddWithValue("dt", h.DocType); cmd.Parameters.AddWithValue("q", (object?)h.QuotationId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("by", (object?)h.CreatedBy ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task UpdateHeaderAsync(NpgsqlConnection c, NpgsqlTransaction tx, HeaderRow h, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            update sales.orders set status=@st, partner_id=@p, partner_name=@pn, partner_doc_type=@pdt, partner_doc_number=@pdn, issue_date=@d, valid_until=@v, notes=@no,
                taxable=@tx, exempt=@ex, unaffected=@un, igv=@igv, igv_rate=@rate, total=@tot, approval_request_id=null, currency_code=@cur where id=@id
            """, c, tx);
        Bind(cmd, h);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static void Bind(NpgsqlCommand cmd, HeaderRow h)
    {
        cmd.Parameters.AddWithValue("id", h.Id); cmd.Parameters.AddWithValue("st", h.Status); cmd.Parameters.AddWithValue("p", h.PartnerId); cmd.Parameters.AddWithValue("pn", h.PartnerName);
        cmd.Parameters.AddWithValue("pdt", h.PartnerDocType); cmd.Parameters.AddWithValue("pdn", (object?)h.PartnerDocNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("d", h.IssueDate); cmd.Parameters.AddWithValue("v", (object?)h.ValidUntil ?? DBNull.Value); cmd.Parameters.AddWithValue("no", (object?)h.Notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("tx", h.Totals.Taxable); cmd.Parameters.AddWithValue("ex", h.Totals.Exempt); cmd.Parameters.AddWithValue("un", h.Totals.Unaffected);
        cmd.Parameters.AddWithValue("igv", h.Totals.Igv); cmd.Parameters.AddWithValue("rate", h.IgvRate); cmd.Parameters.AddWithValue("tot", h.Totals.Total);
        cmd.Parameters.AddWithValue("cur", h.Currency);
    }

    public static async Task ReplaceLinesAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid orderId, IReadOnlyList<LineRow> lines, CancellationToken ct)
    {
        await using (var del = new NpgsqlCommand("delete from sales.order_lines where order_id = @id", c, tx)) { del.Parameters.AddWithValue("id", orderId); await del.ExecuteNonQueryAsync(ct); }
        foreach (var l in lines)
        {
            await using var ins = new NpgsqlCommand("insert into sales.order_lines(order_id, line_no, item_id, item_code, description, uom_code, warehouse_id, kind, quantity, unit_price, discount_pct, affectation, net_amount) values (@o, @n, @i, @c, @d, @u, @w, @k, @q, @p, @ds, @a, @net)", c, tx);
            ins.Parameters.AddWithValue("o", orderId); ins.Parameters.AddWithValue("n", l.LineNo); ins.Parameters.AddWithValue("i", l.ItemId); ins.Parameters.AddWithValue("c", l.ItemCode);
            ins.Parameters.AddWithValue("d", l.Description); ins.Parameters.AddWithValue("u", l.Uom); ins.Parameters.AddWithValue("w", (object?)l.WarehouseId ?? DBNull.Value); ins.Parameters.AddWithValue("k", l.Kind);
            ins.Parameters.AddWithValue("q", l.Qty); ins.Parameters.AddWithValue("p", l.Price); ins.Parameters.AddWithValue("ds", l.Disc); ins.Parameters.AddWithValue("a", l.Aff); ins.Parameters.AddWithValue("net", l.Net);
            await ins.ExecuteNonQueryAsync(ct);
        }
    }

    public static async Task SetStatusAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, string status, Guid? approvalRequest, bool confirmed, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("update sales.orders set status=@s, approval_request_id=@a, confirmed_at = case when @c then now() else confirmed_at end where id=@id", c, tx);
        cmd.Parameters.AddWithValue("s", status); cmd.Parameters.AddWithValue("a", (object?)approvalRequest ?? DBNull.Value); cmd.Parameters.AddWithValue("c", confirmed); cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---------- comprobantes ----------
    public static async Task<InvoiceDto?> InvoiceAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        InvoiceDto? inv;
        await using (var cmd = new NpgsqlCommand("select i.id, i.number, i.order_id, o.number, i.partner_name, i.partner_doc_type, i.partner_doc_number, i.issue_date, i.due_date, i.taxable, i.exempt, i.unaffected, i.igv, i.total, i.cost_of_sales, i.journal_number, i.inventory_number, i.doc_type_code, exists(select 1 from sales.voidings v where v.source_id = i.id), i.operation_date, (select number from sales.invoices p where p.id = i.replaces_id), (select number from sales.invoices n where n.replaces_id = i.id), i.detraction_code, i.detraction_amount, i.is_advance, i.advance_total, i.currency_code, i.exchange_rate from sales.invoices i join sales.orders o on o.id = i.order_id where i.id = @id", c))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            inv = new(r.GetGuid(0), r.GetString(17), r.GetString(1), r.GetGuid(2), r.GetString(3), r.GetString(4), r.GetString(5), S(r, 6), DateOnly.FromDateTime(r.GetDateTime(7)), DateOnly.FromDateTime(r.GetDateTime(8)),
                r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13), r.GetDecimal(14), S(r, 15), S(r, 16), [], Reverted: r.GetBoolean(18),
                OperationDate: r.IsDBNull(19) ? null : r.GetFieldValue<DateOnly>(19), ReplacesNumber: S(r, 20), ReplacedByNumber: S(r, 21),
                DetractionCode: S(r, 22), DetractionAmount: r.GetDecimal(23), IsAdvance: r.GetBoolean(24), AdvanceTotal: r.GetDecimal(25), CurrencyCode: r.GetString(26), ExchangeRate: r.GetDecimal(27));
        }
        var lines = new List<InvoiceLineDto>();
        await using (var cmd = new NpgsqlCommand("select line_no, item_code, description, quantity, unit_price, discount_pct, affectation, net_amount, cost_value from sales.invoice_lines where invoice_id = @id order by line_no", c))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) lines.Add(new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5), r.GetString(6), r.GetDecimal(7), r.GetDecimal(8)));
        }
        var notes = new List<NoteSummary>();
        await using (var cmd = new NpgsqlCommand("select id, doc_type_code, number, reason_code, issue_date, total, exists(select 1 from sales.voidings v where v.source_id = notes.id), (select number from sales.notes x where x.replaces_id = notes.id) from sales.notes where invoice_id = @id order by created_at", c))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) notes.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetFieldValue<DateOnly>(4), r.GetDecimal(5), r.GetBoolean(6), ReplacedByNumber: S(r, 7)));
        }
        return inv with { Lines = lines, Notes = notes };
    }

    public static async Task<NoteDto?> NoteAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        NoteDto? note;
        await using (var cmd = new NpgsqlCommand("""
            select n.id, n.doc_type_code, n.number, n.invoice_id, i.number, i.partner_name, n.reason_code, n.reason, n.issue_date, n.taxable, n.exempt, n.unaffected, n.igv, n.total, n.journal_number, n.inventory_number
            from sales.notes n join sales.invoices i on i.id = n.invoice_id where n.id = @id
            """, c))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            note = new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetGuid(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.GetFieldValue<DateOnly>(8),
                r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), r.GetDecimal(13), r.GetString(14), S(r, 15), []);
        }
        var lines = new List<NoteLineDto>();
        await using (var cmd = new NpgsqlCommand("select line_no, invoice_line_no, item_code, description, quantity, unit_value, affectation, net_amount from sales.note_lines where note_id = @id order by line_no", c))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) lines.Add(new(r.GetInt32(0), r.IsDBNull(1) ? null : r.GetInt32(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetDecimal(5), r.GetString(6), r.GetDecimal(7)));
        }
        return note with { Lines = lines };
    }

    /// <summary>Los últimos meses hasta el de la fecha indicada, incluidos los que no tuvieron ventas.</summary>
    public static async Task<IReadOnlyList<SalesMonth>> SummaryAsync(NpgsqlConnection c, DateOnly today, int months, CancellationToken ct)
    {
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(1 - months);
        await using var cmd = new NpgsqlCommand("""
            select to_char(d.issue_date, 'YYYY-MM'), sum(d.amount), count(*) filter (where d.is_invoice)
            from (
                select id, issue_date, round(total * exchange_rate, 2) as amount, true as is_invoice from sales.invoices
                union all
                select id, issue_date, round(total * exchange_rate, 2) * case when doc_type_code = '07' then -1 else 1 end, false from sales.notes
            ) d
            where d.issue_date >= @first and not exists (select 1 from sales.voidings v where v.source_id = d.id)
            group by 1
            """, c);
        cmd.Parameters.AddWithValue("first", first);
        var found = new Dictionary<string, (decimal Total, int Documents)>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) found[r.GetString(0)] = (r.GetDecimal(1), (int)r.GetInt64(2));
        return Enumerable.Range(0, months).Select(i => first.AddMonths(i).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture))
            .Select(m => found.TryGetValue(m, out var v) ? new SalesMonth(m, v.Total, v.Documents) : new SalesMonth(m, 0, 0)).ToList();
    }

    public static async Task<IReadOnlyList<InvoiceSummary>> InvoicesAsync(NpgsqlConnection c, HttpResponse response, ListPage page, CancellationToken ct) =>
        await page.ReadAsync(c, response, "id, number, partner_name, issue_date, total, doc_type_code, currency_code", "from sales.invoices where true",
            ["number", "partner_name", "partner_doc_number", "to_char(issue_date, 'DD/MM/YYYY')", "total::text"],
            new Dictionary<string, string> { ["number"] = "number", ["type"] = "doc_type_code", ["partner"] = "partner_name", ["date"] = "issue_date", ["total"] = "total" },
            "created_at desc", "id", null,
            r => new InvoiceSummary(r.GetGuid(0), r.GetString(5), r.GetString(1), r.GetString(2), DateOnly.FromDateTime(r.GetDateTime(3)), r.GetDecimal(4), r.GetString(6)), ct);
}
