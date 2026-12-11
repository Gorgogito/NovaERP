using NovaERP.BuildingBlocks.Persistence;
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
    private static IResult Problem(int status, string m) => Results.Problem(m, statusCode: status);
    private static readonly string[] Methods = ["cash", "transfer", "check", "card", "detraction", "other"];

    /// <summary>Detracción aún sin depositar de un documento de treasury.balances (alias b); nunca más que su saldo.</summary>
    private const string DetractionPending = """
        greatest(least((select i.detraction_amount from treasury.open_items i where i.id = b.id)
            - coalesce((select sum(x.amount) from treasury.applications x join treasury.payments h on h.id = x.payment_id
                        where x.open_item_id = b.id and h.reversed_at is null and h.method = 'detraction'), 0), b.balance), 0)
        """;

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/treasury");
        MapOpenings(g);
        MapIgvRegimes(g);
        MapTaxPayments(g);
        MapStatement(g);
        MapRevaluation(g);
        MapReclassification(g);

        // ---------- cuentas de caja y bancos ----------
        g.MapGet("/accounts", (HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(await AccountsAsync(c, ctx.RequestAborted)))).RequireAuthorization(TreasuryPermissions.Read);
        g.MapPost("/accounts", (SaveCashAccountRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, c => SaveAccount(null, r, ctx, c, audit))).RequireAuthorization(TreasuryPermissions.Setup);
        g.MapPut("/accounts/{id:guid}", (Guid id, SaveCashAccountRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, c => SaveAccount(id, r, ctx, c, audit))).RequireAuthorization(TreasuryPermissions.Setup);
        g.MapGet("/accounts/{id:guid}/movements", (Guid id, DateOnly? from, DateOnly? to, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, c => Movements(id, from, to, c, ctx.RequestAborted))).RequireAuthorization(TreasuryPermissions.Read);

        // ---------- saldos ----------
        g.MapGet("/open-items", (string kind, Guid? partnerId, bool? all, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(await OpenItemsAsync(c, kind, partnerId, all == true, ctx.RequestAborted)))).RequireAuthorization(TreasuryPermissions.Read);
        g.MapGet("/aging", (string kind, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(Aging(await OpenItemsAsync(c, kind, null, false, ctx.RequestAborted))))).RequireAuthorization(TreasuryPermissions.Read);

        // ---------- cobros y pagos ----------
        g.MapGet("/payments", (string? kind, HttpContext ctx, ITenantDatabase db, IElectronicInvoicing einv) =>
            db.RunAsync(ctx, async c => Results.Ok(await WithElectronic(c, einv, await PaymentsAsync(c, ctx.Response, ListPage.From(ctx.Request), kind, ctx.RequestAborted), ctx.RequestAborted)))).RequireAuthorization(TreasuryPermissions.Read);
        g.MapGet("/payments/{id:guid}", (Guid id, HttpContext ctx, ITenantDatabase db, IElectronicInvoicing einv) =>
            db.RunAsync(ctx, async c => await WithElectronic(c, einv, id, ctx.RequestAborted) is { } p ? Results.Ok(p) : Results.NotFound())).RequireAuthorization(TreasuryPermissions.Read);
        g.MapPost("/payments", (PaymentRequest r, HttpContext ctx, ITenantDatabase db, INumberSeries numbering, IJournalPosting journal, IAuditWriter audit, IParameters pars, IAccountingBooks books, IElectronicInvoicing einv, ITaxRegistry registry, IExchangeRates rates) =>
            db.RunAsync(ctx, c => Pay(r, ctx, c, numbering, journal, audit, pars, books, einv, registry, rates))).RequireAuthorization(TreasuryPermissions.Read);   // el permiso de cobrar o pagar se comprueba según el documento
        g.MapPost("/payments/{id:guid}/reverse", (Guid id, ReversePaymentRequest r, HttpContext ctx, ITenantDatabase db, IJournalPosting journal, IAuditWriter audit, IElectronicInvoicing einv) =>
            db.RunAsync(ctx, c => Reverse(id, r, ctx, c, journal, audit, einv))).RequireAuthorization(TreasuryPermissions.Reverse);
        g.MapPost("/payments/{id:guid}/reconcile", (Guid id, ReconcileRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, async c =>
            {
                var ct = ctx.RequestAborted;
                var p = await PaymentAsync(c, id, ct);
                if (p is null) return Results.NotFound();
                if (p.IsReversed) return Problem(409, "Un movimiento revertido no se concilia.");
                if (r.Date is { } d && (d < p.Date || d > PeruTime.Today)) return Problem(400, "La fecha del extracto debe estar entre la del movimiento y hoy.");
                await using var tx = await c.BeginTransactionAsync(ct);
                // Lo casado con el extracto se desvincula desde allí: si no, la línea quedaría apuntando a un movimiento sin conciliar.
                await using (var q = new NpgsqlCommand("select exists(select 1 from treasury.statement_lines where payment_id = @id)", c, tx))
                {
                    q.Parameters.AddWithValue("id", id);
                    if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "El movimiento está casado con el extracto bancario: desvincúlelo desde allí.");
                }
                await using (var up = new NpgsqlCommand("update treasury.payments set reconciled_on = @d where id = @id and reversed_at is null", c, tx))
                { up.Parameters.AddWithValue("id", id); up.Parameters.AddWithValue("d", (object?)r.Date ?? DBNull.Value); await up.ExecuteNonQueryAsync(ct); }
                await audit.WriteAsync(c, tx, ctx, "treasury.reconcile", "treasury_payment", id.ToString(), new { p.Number, r.Date }, ct);
                await tx.CommitAsync(ct);
                return Results.Ok(await PaymentAsync(c, id, ct));
            })).RequireAuthorization(TreasuryPermissions.Reconcile);
    }

    private static async Task<IReadOnlyList<CashAccountDto>> AccountsAsync(NpgsqlConnection c, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("select id, code, name, kind, ledger_code, bank_name, bank_account, is_active, currency_code from treasury.accounts order by code", c);
        var list = new List<CashAccountDto>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.GetBoolean(7), r.GetString(8)));
        return list;
    }

    private static async Task<IResult> SaveAccount(Guid? id, SaveCashAccountRequest r, HttpContext ctx, NpgsqlConnection c, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var code = r.Code?.Trim().ToUpperInvariant() ?? ""; var name = r.Name?.Trim() ?? ""; var ledger = r.LedgerCode?.Trim() ?? "";
        if (code.Length is < 1 or > 12 || name.Length is < 2 or > 100) return Problem(400, "Indique código (hasta 12) y nombre de la cuenta.");
        if (r.Kind is not ("cash" or "bank")) return Problem(400, "Tipo de cuenta: cash (caja) o bank (banco).");
        if (!ledger.StartsWith("10", StringComparison.Ordinal) || !ledger.All(char.IsAsciiDigit)) return Problem(400, "La cuenta contable debe ser de efectivo (elemento 10, p. ej. 101 o 104).");

        var currency = r.CurrencyCode ?? ForeignCurrencies.Local;
        if (currency is not ("PEN" or "USD" or "EUR")) return Problem(400, "Moneda no admitida (PEN, USD o EUR).");

        await using var tx = await c.BeginTransactionAsync(ct);
        var accountId = id ?? Guid.NewGuid();
        if (id is not null)
        {
            await using var q = new NpgsqlCommand("select exists(select 1 from treasury.accounts a where a.id = @id and a.currency_code <> @c and (exists(select 1 from treasury.payments p where p.account_id = a.id) or exists(select 1 from treasury.openings o where o.account_id = a.id)))", c, tx);
            q.Parameters.AddWithValue("id", accountId); q.Parameters.AddWithValue("c", currency);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "La cuenta ya tiene movimientos: su moneda no se cambia.");
        }
        await using (var cmd = new NpgsqlCommand(id is null
            ? "insert into treasury.accounts(id, code, name, kind, ledger_code, bank_name, bank_account, is_active, currency_code) values (@id, @c, @n, @k, @l, @bn, @ba, @a, @cur) on conflict (code) do nothing"
            : "update treasury.accounts set code = @c, name = @n, kind = @k, ledger_code = @l, bank_name = @bn, bank_account = @ba, is_active = @a, currency_code = @cur where id = @id and not exists (select 1 from treasury.accounts o where o.code = @c and o.id <> @id)", c, tx))
        {
            cmd.Parameters.AddWithValue("id", accountId); cmd.Parameters.AddWithValue("c", code); cmd.Parameters.AddWithValue("n", name); cmd.Parameters.AddWithValue("k", r.Kind);
            cmd.Parameters.AddWithValue("l", ledger); cmd.Parameters.AddWithValue("bn", (object?)r.BankName?.Trim() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("ba", (object?)r.BankAccount?.Trim() ?? DBNull.Value); cmd.Parameters.AddWithValue("a", r.IsActive); cmd.Parameters.AddWithValue("cur", currency);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) return Problem(409, "Ya existe otra cuenta con ese código, o la cuenta no existe.");
        }
        await audit.WriteAsync(c, tx, ctx, id is null ? "treasury.account_create" : "treasury.account_update", "treasury_account", accountId.ToString(), new { code, ledger }, ct);
        await tx.CommitAsync(ct);
        var dto = (await AccountsAsync(c, ct)).Single(a => a.Id == accountId);
        return id is null ? Results.Created($"/api/treasury/accounts/{accountId}", dto) : Results.Ok(dto);
    }

    private static async Task<IReadOnlyList<OpenItemDto>> OpenItemsAsync(NpgsqlConnection c, string kind, Guid? partnerId, bool all, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"""
            select id, source_id, kind, partner_id, partner_name, doc_type, number, issue_date, due_date, amount, adjusted, applied, balance, on_hold,
                   (select i.withholding_rate from treasury.open_items i where i.id = b.id), {DetractionPending}, currency_code, exchange_rate
            from treasury.balances b where kind = @k and (@p::uuid is null or partner_id = @p::uuid) and (@all or balance <> 0)
            order by due_date, number limit 500
            """, c);
        cmd.Parameters.AddWithValue("k", kind); cmd.Parameters.AddWithValue("p", (object?)partnerId ?? DBNull.Value); cmd.Parameters.AddWithValue("all", all);
        var list = new List<OpenItemDto>();
        var today = PeruTime.Today;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var due = r.GetFieldValue<DateOnly>(8);
            list.Add(new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetGuid(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetFieldValue<DateOnly>(7), due,
                r.GetDecimal(9), r.GetDecimal(10), r.GetDecimal(11), r.GetDecimal(12), Math.Max(0, today.DayNumber - due.DayNumber), r.GetBoolean(13), r.GetDecimal(14), r.GetDecimal(15), r.GetString(16), r.GetDecimal(17)));
        }
        return list;
    }

    private static IReadOnlyList<AgingRow> Aging(IReadOnlyList<OpenItemDto> items) =>
        items.GroupBy(i => (i.PartnerId, i.PartnerName, i.CurrencyCode)).Select(g =>
        {
            decimal Sum(int min, int max) => g.Where(i => i.DaysOverdue >= min && i.DaysOverdue <= max).Sum(i => i.Balance);
            return new AgingRow(g.Key.PartnerId, g.Key.PartnerName, Sum(0, 0), Sum(1, 30), Sum(31, 60), Sum(61, 90), Sum(91, int.MaxValue), g.Sum(i => i.Balance), g.Key.CurrencyCode);
        }).OrderByDescending(a => a.Total).ToList();

    private const string PaymentCols = """
        p.id, p.number, p.kind, p.flow, p.date, p.partner_id, p.partner_name, p.account_id, a.name, p.method, p.reference, p.amount, p.journal_number, p.reconciled_on, p.reversed_at is not null, p.edoc_number, p.currency_code, p.exchange_rate
        """;

    private const string PaymentFrom = "from treasury.payments p join treasury.accounts a on a.id = p.account_id";

    private static PaymentSummary ReadPayment(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetFieldValue<DateOnly>(4), r.GetGuid(5), r.GetString(6),
        r.GetGuid(7), r.GetString(8), r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10), r.GetDecimal(11), r.GetString(12), r.IsDBNull(13) ? null : r.GetFieldValue<DateOnly>(13), r.GetBoolean(14), r.IsDBNull(15) ? null : r.GetString(15), CurrencyCode: r.GetString(16), ExchangeRate: r.GetDecimal(17));

    private static async Task<IReadOnlyList<PaymentSummary>> PaymentsAsync(NpgsqlConnection c, HttpResponse response, ListPage page, string? kind, CancellationToken ct) =>
        await page.ReadAsync(c, response, PaymentCols, $"{PaymentFrom} where (@k::text is null or p.kind = @k::text)",
            ["p.number", "p.partner_name", "a.name", "p.reference", "p.journal_number", "p.edoc_number", "to_char(p.date, 'DD/MM/YYYY')", "p.amount::text"],
            new Dictionary<string, string>
            {
                ["number"] = "p.number", ["date"] = "p.date", ["partner"] = "p.partner_name", ["account"] = "a.name",
                ["amount"] = "p.amount", ["entry"] = "p.journal_number", ["reconciled"] = "p.reconciled_on",
            },
            "p.created_at desc", "p.id", p => p.AddWithValue("k", (object?)kind ?? DBNull.Value), ReadPayment, ct);

    private static async Task<PaymentDto?> PaymentAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        PaymentSummary p;
        await using (var cmd = new NpgsqlCommand($"select {PaymentCols} {PaymentFrom} where p.id = @id", c))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            p = ReadPayment(r);
        }
        var lines = new List<PaymentLineDto>();
        await using (var cmd = new NpgsqlCommand("select o.id, o.doc_type, o.number, x.amount, x.retention, x.perception, x.certificate from treasury.applications x join treasury.open_items o on o.id = x.open_item_id where x.payment_id = @id order by o.number", c))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) lines.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5), r.IsDBNull(6) ? null : r.GetString(6)));
        }
        return new(p.Id, p.Number, p.Kind, p.Flow, p.Date, p.PartnerId, p.PartnerName, p.AccountId, p.AccountName, p.Method, p.Reference, p.Amount, p.JournalNumber, p.ReconciledOn, p.IsReversed, lines, p.ElectronicNumber, CurrencyCode: p.CurrencyCode, ExchangeRate: p.ExchangeRate);
    }

    private static async Task<IReadOnlyList<PaymentSummary>> WithElectronic(NpgsqlConnection c, IElectronicInvoicing einv, IReadOnlyList<PaymentSummary> rows, CancellationToken ct)
    {
        var ids = rows.Where(p => p.ElectronicNumber is not null).Select(p => p.Id).ToList();
        if (ids.Count == 0) return rows;
        var statuses = await einv.StatusesAsync(c, ids, ct);
        return rows.Select(p => statuses.TryGetValue(p.Id, out var s) ? p with { ElectronicStatus = s } : p).ToList();
    }

    private static async Task<PaymentDto?> WithElectronic(NpgsqlConnection c, IElectronicInvoicing einv, Guid id, CancellationToken ct)
    {
        var dto = await PaymentAsync(c, id, ct);
        if (dto?.ElectronicNumber is null) return dto;
        return await einv.GetAsync(c, id, ct) is { } e ? dto with { ElectronicStatus = e.Status, ReversalPending = e.VoidPending } : dto;
    }

    private static async Task<IResult> Pay(PaymentRequest r, HttpContext ctx, NpgsqlConnection c, INumberSeries numbering, IJournalPosting journal, IAuditWriter audit, IParameters pars, IAccountingBooks books,
        IElectronicInvoicing einv, ITaxRegistry registry, IExchangeRates rates)
    {
        var ct = ctx.RequestAborted;
        if (r.Lines is null || r.Lines.Count == 0 || r.Lines.Count > 100) return Problem(400, "Indique de 1 a 100 documentos.");
        if (r.Lines.Select(l => l.OpenItemId).Distinct().Count() != r.Lines.Count) return Problem(400, "Hay documentos repetidos.");
        if (r.Lines.Any(l => l.Amount == 0 || decimal.Round(l.Amount, 2) != l.Amount)) return Problem(400, "Cada importe debe ser distinto de cero y tener hasta 2 decimales.");
        if (r.Lines.Any(l => l.Amount > 0) && r.Lines.Any(l => l.Amount < 0)) return Problem(400, "No mezcle cobros/pagos con devoluciones de saldos a favor.");
        if (!Methods.Contains(r.Method)) return Problem(400, "Medio de pago inválido.");
        if (r.Reference is { Length: > 60 }) return Problem(400, "La referencia es demasiado larga.");
        if (r.Method == "detraction" && (string.IsNullOrWhiteSpace(r.Reference) || r.Lines.Any(l => l.Amount < 0)))
            return Problem(400, "El depósito de detracción necesita el número de constancia como referencia.");
        static bool BadTax(decimal v) => v < 0 || decimal.Round(v, 2) != v;
        if (r.Lines.Any(l => BadTax(l.Retention) || BadTax(l.Perception))) return Problem(400, "La retención y la percepción no pueden ser negativas y admiten 2 decimales.");
        if (r.Lines.Any(l => l.Retention > 0 && l.Perception > 0)) return Problem(400, "Un documento no lleva retención y percepción a la vez.");
        if (r.Lines.Any(l => (l.Retention > 0 || l.Perception > 0) && (l.Amount <= 0 || r.Method == "detraction")))
            return Problem(400, "La retención y la percepción no aplican a devoluciones ni a depósitos de detracción.");
        if (r.Lines.Any(l => l.Certificate is { Length: > 20 })) return Problem(400, "El número del comprobante de retención o percepción admite 20 caracteres.");
        var date = r.Date ?? PeruTime.Today;
        if (date > PeruTime.Today || date.Year < 2000) return Problem(400, "La fecha no puede ser futura.");

        await using var tx = await c.BeginTransactionAsync(ct);
        // Se bloquean los documentos (en orden) para que dos cobros simultáneos no excedan el saldo.
        var ids = r.Lines.Select(l => l.OpenItemId).Order().ToArray();
        await using (var q = new NpgsqlCommand("select id from treasury.open_items where id = any(@ids) order by id for update", c, tx))
        { q.Parameters.AddWithValue("ids", ids); await q.ExecuteNonQueryAsync(ct); }

        var items = new Dictionary<Guid, (string Kind, Guid Partner, string PartnerName, string Number, DateOnly Issue, string Account, bool Hold, decimal Balance, string Currency, decimal LocalBalance)>();
        await using (var q = new NpgsqlCommand("select id, kind, partner_id, partner_name, number, issue_date, account_code, on_hold, balance, currency_code, local_balance from treasury.balances where id = any(@ids)", c, tx))
        {
            q.Parameters.AddWithValue("ids", ids);
            await using var rd = await q.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
                items[rd.GetGuid(0)] = (rd.GetString(1), rd.GetGuid(2), rd.GetString(3), rd.GetString(4), rd.GetFieldValue<DateOnly>(5), rd.GetString(6), rd.GetBoolean(7), rd.GetDecimal(8), rd.GetString(9), rd.GetDecimal(10));
        }
        if (items.Count != ids.Length) return Problem(404, "Algún documento no existe o está anulado.");
        if (items.Values.Select(i => (i.Kind, i.Partner)).Distinct().Count() != 1) return Problem(400, "Todos los documentos deben ser del mismo tercero y del mismo tipo (por cobrar o por pagar).");
        var first = items.Values.First();
        var kind = first.Kind;
        var currency = first.Currency;
        var foreign = currency != ForeignCurrencies.Local;
        if (items.Values.Any(i => i.Currency != currency)) return Problem(400, "Los documentos de un mismo cobro o pago deben estar en la misma moneda.");
        if (foreign && (r.Method == "detraction" || r.Lines.Any(l => l.Retention > 0 || l.Perception > 0)))
            return Problem(409, "La detracción, retención y percepción en moneda extranjera aún no se soportan.");
        decimal exchange = 1m;
        if (foreign)
        {
            // Cobros al tipo de cambio compra y pagos al de venta; puede indicarse el que aplicó el banco.
            if (r.ExchangeRate is { } given && (given <= 0 || given > 1000 || decimal.Round(given, 6) != given)) return Problem(400, "Tipo de cambio inválido.");
            var published = r.ExchangeRate is null ? await rates.OnAsync(c, currency, date, ct) : null;
            if (r.ExchangeRate is null && published is null) return Problem(409, $"Registre el tipo de cambio de {currency} al {date:dd/MM/yyyy} (o anterior) o indíquelo en el movimiento.");
            exchange = r.ExchangeRate ?? ((kind == OpenItemKinds.Receivable) == (r.Lines.Sum(l => l.Amount) > 0) ? published!.Buy : published!.Sell);
        }
        else if (r.ExchangeRate is not (null or 1m)) return Problem(400, "El tipo de cambio solo aplica a moneda extranjera.");
        if (!ctx.User.HasClaim("perm", kind == OpenItemKinds.Receivable ? TreasuryPermissions.Collect : TreasuryPermissions.Pay)) return Results.Forbid();

        foreach (var l in r.Lines)
        {
            var i = items[l.OpenItemId];
            if (i.Hold) return Problem(409, $"{i.Number} tiene una anulación en curso.");
            if (date < i.Issue) return Problem(400, $"La fecha es anterior a la emisión de {i.Number}.");
            if (Math.Sign(l.Amount) != Math.Sign(i.Balance) || Math.Abs(l.Amount) > Math.Abs(i.Balance)) return Problem(409, $"{i.Number}: el importe excede el saldo ({i.Balance:0.00}).");
        }

        var taxed = r.Lines.Where(l => l.Retention > 0 || l.Perception > 0).ToList();
        // Quien paga siendo agente de retención debe decidir sobre la retención en cada pago, aunque no la haya indicado.
        var mayRetain = kind == OpenItemKinds.Payable && r.Method != "detraction";
        var regimeDocuments = taxed.Count > 0 || mayRetain ? await RegimeDocumentsAsync(c, tx, ids, ct) : [];
        if ((taxed.Count > 0 || mayRetain) && await CheckIgvRegimesAsync(c, tx, pars, registry, r.Lines, regimeDocuments, kind, r.Method, date, ct) is { } regimeProblem) return Problem(409, regimeProblem);

        if (r.Method == "detraction")
        {
            var pending = new Dictionary<Guid, decimal>();
            await using (var q = new NpgsqlCommand($"select b.id, {DetractionPending} from treasury.balances b where b.id = any(@ids)", c, tx))
            {
                q.Parameters.AddWithValue("ids", ids);
                await using var rd = await q.ExecuteReaderAsync(ct);
                while (await rd.ReadAsync(ct)) pending[rd.GetGuid(0)] = rd.GetDecimal(1);
            }
            foreach (var l in r.Lines)
                if (l.Amount > pending[l.OpenItemId]) return Problem(409, $"{items[l.OpenItemId].Number}: la detracción pendiente es {pending[l.OpenItemId]:0.00}.");
        }

        // Bancarización: pagar en efectivo una obligación grande hace perder la deducción y el crédito fiscal.
        if (kind == OpenItemKinds.Payable && r.Method == "cash" && !r.AcceptNonDeductible)
        {
            var limit = await pars.GetAsync(c, TreasuryParameters.BankingThreshold, date, ct) is { } p
                && decimal.TryParse(p.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : TreasuryParameters.DefaultBankingThreshold;
            await using var q = new NpgsqlCommand("select number from treasury.open_items where id = any(@ids) and round(amount * exchange_rate, 2) >= @l order by number limit 1", c, tx);
            q.Parameters.AddWithValue("ids", ids); q.Parameters.AddWithValue("l", limit);
            if (await q.ExecuteScalarAsync(ct) is string big)
                return Problem(409, $"{big} alcanza el umbral de bancarización ({limit:0.00}): págelo por banco o confirme que no tendrá deducción ni crédito fiscal.");
        }

        string accountName; string ledger; string accountCurrency;
        await using (var q = new NpgsqlCommand("select name, ledger_code, currency_code from treasury.accounts where id = @id and is_active", c, tx))
        {
            q.Parameters.AddWithValue("id", r.AccountId);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Problem(400, "La cuenta de caja o banco no existe o está inactiva.");
            accountName = rd.GetString(0); ledger = rd.GetString(1); accountCurrency = rd.GetString(2);
        }
        if (accountCurrency != currency) return Problem(409, $"La cuenta «{accountName}» es en {accountCurrency}; los documentos, en {currency}.");
        // Los fondos de detracciones son restringidos: su cuenta contable no puede compartirse con otra caja o banco (revisión contable A4).
        if (r.Method == "detraction")
        {
            await using var q = new NpgsqlCommand("select name from treasury.accounts where is_active and id <> @id and ledger_code = @l limit 1", c, tx);
            q.Parameters.AddWithValue("id", r.AccountId); q.Parameters.AddWithValue("l", ledger);
            if (await q.ExecuteScalarAsync(ct) is string other)
                return Problem(409, $"La cuenta «{accountName}» usa la cuenta contable {ledger}, igual que «{other}»: los fondos de detracciones van en una cuenta contable propia (p. ej. 1042).");
        }

        var signed = r.Lines.Sum(l => l.Amount);
        var gross = Math.Abs(signed);
        // Entra dinero al cobrar (saldo por cobrar positivo) o al recuperar un saldo a favor frente a un proveedor.
        var flow = (kind == OpenItemKinds.Receivable) == (signed > 0) ? "in" : "out";
        var (type, code, label) = flow == "in" ? ("treasury.collection", "CB", "Cobro") : ("treasury.payment", "PG", "Pago");
        await numbering.EnsureAsync(c, tx, type, code, ct);
        var number = (await numbering.NextAsync(c, tx, type, code, ct)).Formatted;

        // Una línea por documento cancelado, con su tercero y comprobante (Libro Diario y Mayor).
        var documents = new Dictionary<Guid, JournalDocument>();
        var withholdings = new Dictionary<Guid, (decimal Rate, string Account, decimal Applied)>();
        await using (var q = new NpgsqlCommand("""
            select i.id, i.party_doc_type, i.party_doc_number, i.doc_type, i.number, i.issue_date, i.due_date, i.withholding_rate, i.withholding_account, b.applied
            from treasury.open_items i join treasury.balances b on b.id = i.id where i.id = any(@ids)
            """, c, tx))
        {
            q.Parameters.AddWithValue("ids", ids);
            await using var rd = await q.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
            {
                documents[rd.GetGuid(0)] = JournalDocument.For(rd.IsDBNull(1) ? null : rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2), rd.GetString(3), rd.GetString(4),
                    rd.GetFieldValue<DateOnly>(5), rd.GetFieldValue<DateOnly>(6));
                if (rd.GetDecimal(7) > 0) withholdings[rd.GetGuid(0)] = (rd.GetDecimal(7), rd.GetString(8), rd.GetDecimal(9));
            }
        }
        var lines = new List<JournalLineDraft>();
        decimal withheld = 0;
        var cleared = new Dictionary<Guid, decimal>();        // soles que salen del saldo de cada documento
        foreach (var l in r.Lines)
        {
            var item = items[l.OpenItemId];
            var value = Math.Abs(l.Amount);
            var text = $"{label} de {item.Number}";
            var local = !foreign ? value
                : value == Math.Abs(item.Balance) ? Math.Abs(item.LocalBalance)
                : decimal.Round(Math.Abs(item.LocalBalance) * value / Math.Abs(item.Balance), 2, MidpointRounding.AwayFromZero);
            cleared[l.OpenItemId] = Math.Sign(l.Amount) * local;
            lines.Add(new(item.Account, flow == "in" ? 0 : local, flow == "in" ? local : 0, text, Document: documents[l.OpenItemId],
                ForeignCurrency: foreign ? currency : null, ForeignAmount: foreign ? value : null));
            // Retención sobre el acumulado pagado, para que los parciales sumen exactamente la retención del total.
            if (flow == "out" && withholdings.TryGetValue(l.OpenItemId, out var w))
            {
                var part = decimal.Round((w.Applied + value) * w.Rate, 2, MidpointRounding.AwayFromZero) - decimal.Round(w.Applied * w.Rate, 2, MidpointRounding.AwayFromZero);
                if (part > 0) { withheld += part; lines.Add(new(w.Account, 0, part, $"Retención de {item.Number}", Document: documents[l.OpenItemId])); }
            }
        }
        var electronic = taxed.Count > 0 ? await ElectronicRequestAsync(c, tx, pars, numbering, r.Lines, regimeDocuments, kind, date, ct) : null;
        var electronicNumber = electronic is null ? null : $"{electronic.Series}-{electronic.Number:00000000}";

        // Retención y percepción del IGV: la retención no mueve caja; la percepción se cobra o paga además del documento.
        if (taxed.Count > 0)
        {
            async Task<string> Account(string key, string subaccount) =>
                (await pars.GetAsync(c, key, date, ct))?.Value ?? await books.ResolveAsync(c, subaccount, ct);
            var retentionAccount = await Account(TreasuryParameters.RetentionAccount, IgvAccounts.Retention);
            var perceptionAccount = await Account(TreasuryParameters.PerceptionAccount, IgvAccounts.Perception);
            foreach (var l in taxed)
            {
                var number2 = items[l.OpenItemId].Number;
                var own = electronic is not null && (kind == OpenItemKinds.Payable ? l.Retention > 0 : l.Perception > 0);
                var sustain = own ? electronicNumber : l.Certificate?.Trim();
                var certificate = string.IsNullOrEmpty(sustain) ? "" : $" (comprobante {sustain})";
                var document = documents[l.OpenItemId];
                if (l.Retention > 0)
                    lines.Add(flow == "in" ? new(retentionAccount, l.Retention, 0, $"Retención IGV de {number2}{certificate}", Document: document)
                                           : new(retentionAccount, 0, l.Retention, $"Retención IGV de {number2}{certificate}", Document: document));
                if (l.Perception > 0)
                    lines.Add(flow == "in" ? new(perceptionAccount, 0, l.Perception, $"Percepción IGV de {number2}{certificate}", Document: document)
                                           : new(perceptionAccount, l.Perception, 0, $"Percepción IGV de {number2}{certificate}", Document: document));
            }
        }
        var amount = gross - withheld - r.Lines.Sum(l => l.Retention) + r.Lines.Sum(l => l.Perception);   // lo que realmente entra o sale de la cuenta
        if (amount <= 0) return Problem(409, "El importe que entra o sale de caja debe ser mayor que cero.");
        var cash = ForeignCurrencies.ToLocal(amount, exchange);
        lines.Insert(0, new(ledger, flow == "in" ? cash : 0, flow == "in" ? 0 : cash, $"{label} {number}", ForeignCurrency: foreign ? currency : null, ForeignAmount: foreign ? amount : null));
        // Diferencia de cambio realizada: lo que entra o sale en soles contra lo que se da de baja del saldo.
        if (foreign)
        {
            var difference = lines.Sum(x => x.Debit) - lines.Sum(x => x.Credit);
            if (difference > 0) lines.Add(new(await books.ExchangeAccountAsync(c, true, ct), 0, difference, $"Diferencia de cambio {number}"));
            else if (difference < 0) lines.Add(new(await books.ExchangeAccountAsync(c, false, ct), -difference, 0, $"Diferencia de cambio {number}"));
        }
        var je = await journal.PostAsync(c, tx, new(date, $"{label} {number} — {first.PartnerName}", type, number, lines), CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");

        var id = Guid.NewGuid();
        await using (var ins = new NpgsqlCommand("""
            insert into treasury.payments(id, number, kind, flow, date, partner_id, partner_name, account_id, method, reference, amount, journal_entry_id, journal_number, created_by, edoc_number, currency_code, exchange_rate)
            values (@id, @n, @k, @f, @d, @p, @pn, @a, @m, @ref, @am, @je, @jn, @by, @edoc, @cur, @xr)
            """, c, tx))
        {
            ins.Parameters.AddWithValue("id", id); ins.Parameters.AddWithValue("n", number); ins.Parameters.AddWithValue("k", kind); ins.Parameters.AddWithValue("f", flow);
            ins.Parameters.AddWithValue("d", date); ins.Parameters.AddWithValue("p", first.Partner); ins.Parameters.AddWithValue("pn", first.PartnerName); ins.Parameters.AddWithValue("a", r.AccountId);
            ins.Parameters.AddWithValue("m", r.Method); ins.Parameters.AddWithValue("ref", (object?)r.Reference?.Trim() ?? DBNull.Value); ins.Parameters.AddWithValue("am", amount);
            ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number); ins.Parameters.AddWithValue("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value);
            ins.Parameters.AddWithValue("edoc", (object?)electronicNumber ?? DBNull.Value);
            ins.Parameters.AddWithValue("cur", currency); ins.Parameters.AddWithValue("xr", exchange);
            await ins.ExecuteNonQueryAsync(ct);
        }
        foreach (var l in r.Lines)
        {
            await using var ins = new NpgsqlCommand("insert into treasury.applications(payment_id, open_item_id, amount, retention, perception, certificate, local_amount) values (@p, @o, @a, @r, @pe, @ce, @lo)", c, tx);
            ins.Parameters.AddWithValue("p", id); ins.Parameters.AddWithValue("o", l.OpenItemId); ins.Parameters.AddWithValue("a", l.Amount);
            ins.Parameters.AddWithValue("r", l.Retention); ins.Parameters.AddWithValue("pe", l.Perception); ins.Parameters.AddWithValue("lo", cleared[l.OpenItemId]);
            var sustains = electronic is not null && (kind == OpenItemKinds.Payable ? l.Retention > 0 : l.Perception > 0) ? electronicNumber : l.Certificate?.Trim();
            ins.Parameters.AddWithValue("ce", string.IsNullOrEmpty(sustains) ? DBNull.Value : sustains);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await audit.WriteAsync(c, tx, ctx, flow == "in" ? "treasury.collect" : "treasury.pay", "treasury_payment", id.ToString(), new { number, amount, account = accountName, partner = first.PartnerName, journal = je.Entry.Number }, ct);
        if (electronic is not null)
        {
            var prep = await einv.PrepareWithholdingAsync(c, tx, id, electronic, ct);
            if (!prep.Ok) return Problem(409, $"Facturación electrónica: {prep.Error}");
        }
        await tx.CommitAsync(ct);
        // El envío ocurre después de confirmar: una falla del OSE no deshace el movimiento (queda pendiente y se reintenta).
        if (electronic is not null)
            try { await einv.SendAsync(c, id, ct); } catch (Exception e) when (e is not OperationCanceledException) { /* el estado del comprobante ya refleja el error */ }
        return Results.Created($"/api/treasury/payments/{id}", await WithElectronic(c, einv, id, ct));
    }

    private static async Task<IResult> Reverse(Guid id, ReversePaymentRequest r, HttpContext ctx, NpgsqlConnection c, IJournalPosting journal, IAuditWriter audit, IElectronicInvoicing einv)
    {
        var ct = ctx.RequestAborted;
        var reason = r.Reason?.Trim() ?? "";
        if (reason.Length is < 3 or > 200) return Problem(400, "Indique el motivo de la reversa (3 a 200 caracteres).");

        await using var tx = await c.BeginTransactionAsync(ct);
        Guid entry; string number; bool reversed, reconciled;
        await using (var q = new NpgsqlCommand("select journal_entry_id, number, reversed_at is not null, exists (select 1 from treasury.payments o where o.journal_entry_id = payments.journal_entry_id and o.reconciled_on is not null) from treasury.payments where id = @id for update", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var rd = await q.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return Results.NotFound();
            entry = rd.GetGuid(0); number = rd.GetString(1); reversed = rd.GetBoolean(2); reconciled = rd.GetBoolean(3);
        }
        if (reversed) return Problem(409, "El movimiento ya está revertido.");
        if (reconciled) return Problem(409, "El movimiento está conciliado: quite primero la conciliación.");
        // Con comprobante de retención o percepción: si SUNAT ya lo aceptó se informa su reversión y el movimiento se revierte al aceptarse.
        var edoc = await einv.GetAsync(c, id, ct);
        if (edoc is { Status: EDocStatuses.Accepted, VoidedAt: null })
        {
            var request = await einv.RequestVoidAsync(c, tx, id, reason, CurrentUser.Id(ctx), ct);
            if (!request.Ok) return Problem(409, request.Error!);
            await audit.WriteAsync(c, tx, ctx, "treasury.reversal_request", "treasury_payment", id.ToString(), new { number, reason, edoc = edoc.Number }, ct);
            await tx.CommitAsync(ct);
            await einv.ProcessBatchAsync(c, request.BatchId!.Value, ct);
            return Results.Ok(await WithElectronic(c, einv, id, ct));
        }
        if (edoc is { Status: EDocStatuses.Pending or EDocStatuses.SendError } && await einv.DiscardUnsentAsync(c, tx, id, reason, ct) is { } why) return Problem(409, why);
        var je = await journal.ReverseAsync(c, tx, entry, PeruTime.Today, $"Reversa de {number}: {reason}", CurrentUser.Id(ctx), ct);
        if (!je.Ok) return Problem(409, $"Contabilidad: {je.Error}");
        // Un traspaso entre cuentas son dos filas con el mismo asiento: se revierten juntas.
        await using (var up = new NpgsqlCommand("update treasury.payments set reversed_at = now(), reversal_reason = @r where id = @id or (journal_entry_id = @je and reversed_at is null)", c, tx))
        { up.Parameters.AddWithValue("id", id); up.Parameters.AddWithValue("je", entry); up.Parameters.AddWithValue("r", reason); await up.ExecuteNonQueryAsync(ct); }
        await audit.WriteAsync(c, tx, ctx, "treasury.reverse", "treasury_payment", id.ToString(), new { number, reason }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await WithElectronic(c, einv, id, ct));
    }

    /// <summary>Movimientos de tesorería de una cuenta (no incluye asientos manuales sobre la misma cuenta contable).</summary>
    private static async Task<IResult> Movements(Guid accountId, DateOnly? from, DateOnly? to, NpgsqlConnection c, CancellationToken ct)
    {
        var end = to ?? PeruTime.Today;
        var start = from ?? new DateOnly(end.Year, 1, 1);
        decimal opening;
        await using (var q = new NpgsqlCommand("select coalesce(sum(case when flow = 'in' then amount else -amount end), 0) from treasury.payments where account_id = @a and reversed_at is null and date < @f", c))
        { q.Parameters.AddWithValue("a", accountId); q.Parameters.AddWithValue("f", start); opening = (decimal)(await q.ExecuteScalarAsync(ct))!; }
        // El saldo inicial es el punto de partida de la cuenta, aunque su fecha caiga dentro del rango consultado.
        await using (var q = new NpgsqlCommand("select coalesce(sum(amount), 0) from treasury.openings where account_id = @a and reversed_at is null and date <= @t", c))
        { q.Parameters.AddWithValue("a", accountId); q.Parameters.AddWithValue("t", end); opening += (decimal)(await q.ExecuteScalarAsync(ct))!; }

        await using var cmd = new NpgsqlCommand($"select {PaymentCols} {PaymentFrom} where p.account_id = @a and p.reversed_at is null and p.date between @f and @t order by p.date, p.created_at", c);
        cmd.Parameters.AddWithValue("a", accountId); cmd.Parameters.AddWithValue("f", start); cmd.Parameters.AddWithValue("t", end);
        var rows = new List<PaymentSummary>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) rows.Add(ReadPayment(r));
        var closing = opening + rows.Sum(p => p.Flow == "in" ? p.Amount : -p.Amount);
        return Results.Ok(new AccountMovementsDto(opening, rows, closing));
    }
}
