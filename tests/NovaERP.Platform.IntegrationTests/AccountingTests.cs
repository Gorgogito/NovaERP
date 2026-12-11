using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.Modules.Accounting.Journal;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Platform.IntegrationTests;

public class JournalValidatorTests
{
    private static JournalEntryDraft D(params JournalLineDraft[] lines) => new(new DateOnly(2026, 12, 1), "Prueba", "manual", null, lines);
    private static JournalLineDraft Dr(string a, decimal v) => new(a, v, 0);
    private static JournalLineDraft Cr(string a, decimal v) => new(a, 0, v);

    [Fact] public void Asiento_cuadrado_es_valido() => Assert.Empty(JournalValidator.Validate(D(Dr("101", 100.50m), Cr("501", 100.50m))));
    [Fact] public void Varias_lineas_que_suman_igual_son_validas() => Assert.Empty(JournalValidator.Validate(D(Dr("101", 118), Cr("70121", 100), Cr("40111", 18))));
    [Fact] public void Descuadrado_se_rechaza() => Assert.Contains(JournalValidator.Validate(D(Dr("101", 100), Cr("501", 99.99m))), e => e.Contains("no cuadra"));
    [Fact] public void Menos_de_dos_lineas_se_rechaza() => Assert.NotEmpty(JournalValidator.Validate(D(Dr("101", 0.01m))));
    [Fact] public void Linea_con_debe_y_haber_o_ninguno_se_rechaza()
    {
        Assert.NotEmpty(JournalValidator.Validate(D(new JournalLineDraft("101", 5, 5), Cr("501", 0.01m))));
        Assert.NotEmpty(JournalValidator.Validate(D(new JournalLineDraft("101", 0, 0), Cr("501", 1))));
    }
    [Fact] public void Importes_negativos_o_con_mas_de_2_decimales_se_rechazan()
    {
        Assert.NotEmpty(JournalValidator.Validate(D(Dr("101", -5), Cr("501", -5))));
        Assert.Contains(JournalValidator.Validate(D(Dr("101", 1.005m), Cr("501", 1.005m))), e => e.Contains("decimales"));
    }
    [Fact] public void Glosa_vacia_o_fecha_absurda_se_rechazan()
    {
        Assert.NotEmpty(JournalValidator.Validate(D(Dr("101", 1), Cr("501", 1)) with { Description = " " }));
        Assert.NotEmpty(JournalValidator.Validate(D(Dr("101", 1), Cr("501", 1)) with { Date = new DateOnly(1999, 1, 1) }));
    }
    [Fact] public void Moneda_original_incompleta_se_rechaza() =>
        Assert.NotEmpty(JournalValidator.Validate(D(new JournalLineDraft("101", 10, 0, null, "USD", null), Cr("501", 10))));
}

public class AccountingApiTests() : TenantApiTestBase("acc")
{
    private static JournalLineDraft Dr(string a, decimal v) => new(a, v, 0);
    private static JournalLineDraft Cr(string a, decimal v) => new(a, 0, v);
    private static CreateEntryRequest Entry(string date, params JournalLineDraft[] lines) => new(DateOnly.Parse(date), "Asiento de prueba", null, lines);

    private async Task<JournalEntryDto> Post(string date, params JournalLineDraft[] lines)
    {
        var res = await Admin.PostAsJsonAsync("/api/accounting/entries", Entry(date, lines));
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<JournalEntryDto>())!;
    }

    private async Task LoadChart() => Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/accounting/accounts/load-template", null)).StatusCode);

    [RequiresPostgresFact]
    public async Task Las_subcuentas_solo_se_crean_en_empresas_nuevas()
    {
        // Empresa con el plan anterior: la 121 ya recibe asientos y se queda así.
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync("/api/accounting/accounts", new CreateAccountRequest("12", "Cuentas por cobrar", "debit", false))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Admin.PostAsJsonAsync("/api/accounting/accounts", new CreateAccountRequest("121", "Facturas por cobrar", "debit", true))).StatusCode);
        await LoadChart();
        var setup = (await (await Admin.PostAsync("/api/sales/setup/apply-defaults", null)).Content.ReadFromJsonAsync<SetupStatus>())!;
        string? Value(string key) => setup.Items.Single(i => i.Key == key).CurrentValue;
        Assert.Equal(("121", "70121", "20111", "772"), (Value("sales.account.receivable"), Value("sales.account.revenue_goods"), Value("sales.account.inventory"), Value("sales.account.interest_income")));
    }

    [RequiresPostgresFact]
    public async Task Plantilla_se_carga_una_vez_y_marca_cuentas_de_detalle()
    {
        var first = (await (await Admin.PostAsync("/api/accounting/accounts/load-template", null)).Content.ReadFromJsonAsync<LoadTemplateResult>())!;
        Assert.True(first.Added > 50);
        var second = (await (await Admin.PostAsync("/api/accounting/accounts/load-template", null)).Content.ReadFromJsonAsync<LoadTemplateResult>())!;
        Assert.Equal((0, first.Added), (second.Added, second.Skipped));

        var accounts = (await Admin.GetFromJsonAsync<AccountDto[]>("/api/accounting/accounts"))!;
        Assert.False(accounts.Single(a => a.Code == "10").IsPosting);   // agrupa 101, 102...
        Assert.True(accounts.Single(a => a.Code == "101").IsPosting);
        Assert.Equal("credit", accounts.Single(a => a.Code == "4011").Nature);
        Assert.Equal("101", (await Admin.GetFromJsonAsync<AccountDto[]>("/api/accounting/accounts?q=caja"))!.Single().Code);
    }

    [RequiresPostgresFact]
    public async Task Reglas_de_alta_de_cuentas()
    {
        await LoadChart();
        HttpStatusCode Create(string code, bool posting = true) =>
            Admin.PostAsJsonAsync("/api/accounting/accounts", new CreateAccountRequest(code, "Nueva", "debit", posting)).Result.StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, Create("1A"));
        Assert.Equal(HttpStatusCode.BadRequest, Create("9"));
        Assert.Equal(HttpStatusCode.Conflict, Create("101"));      // duplicada
        Assert.Equal(HttpStatusCode.Conflict, Create("10101"));    // 101 es de detalle: no admite subcuentas
        Assert.Equal(HttpStatusCode.BadRequest, Create("8800"));   // falta la cuenta 88
        Assert.Equal(HttpStatusCode.Created, Create("1031", true)); // cuelga de 10 (agrupadora)
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/accounting/accounts", new CreateAccountRequest("1032", "X", "otra", true))).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Registra_asiento_numera_y_rechaza_los_invalidos()
    {
        await LoadChart();
        var e1 = await Post("2026-12-01", Dr("101", 1000), Cr("501", 1000));
        Assert.Equal("AS-00000001", e1.Number);
        Assert.Equal((1000m, 1000m), (e1.TotalDebit, e1.TotalCredit));
        Assert.Equal("Caja", e1.Lines[0].AccountName);
        Assert.Equal("AS-00000002", (await Post("2026-12-02", Dr("6011", 50), Cr("101", 50))).Number);

        async Task<HttpStatusCode> Try(params JournalLineDraft[] l) => (await Admin.PostAsJsonAsync("/api/accounting/entries", Entry("2026-12-03", l))).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Dr("101", 10), Cr("501", 9)));      // descuadrado
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Dr("10", 10), Cr("501", 10)));      // cuenta agrupadora
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Dr("999999", 10), Cr("501", 10)));  // inexistente

        await Admin.PutAsJsonAsync("/api/accounting/accounts/501", new UpdateAccountRequest("Capital social", false));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(Dr("101", 10), Cr("501", 10)));     // inactiva

        // un rechazo no consume número
        await Admin.PutAsJsonAsync("/api/accounting/accounts/501", new UpdateAccountRequest("Capital social", true));
        Assert.Equal("AS-00000003", (await Post("2026-12-03", Dr("101", 10), Cr("501", 10))).Number);
    }

    [RequiresPostgresFact]
    public async Task Periodo_cerrado_bloquea_y_al_reabrirse_permite()
    {
        await LoadChart();
        await Post("2026-11-10", Dr("101", 10), Cr("501", 10));
        Assert.Equal(HttpStatusCode.OK, (await Admin.PostAsync("/api/accounting/periods/2026/11/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("/api/accounting/entries", Entry("2026-11-20", Dr("101", 1), Cr("501", 1)))).StatusCode);
        await Post("2026-12-01", Dr("101", 1), Cr("501", 1));   // otro periodo sigue abierto
        await Admin.PostAsync("/api/accounting/periods/2026/11/reopen", null);
        await Post("2026-11-20", Dr("101", 1), Cr("501", 1));
        var periods = (await Admin.GetFromJsonAsync<PeriodDto[]>("/api/accounting/periods"))!;
        Assert.All(periods, p => Assert.Equal("open", p.Status));
    }

    [RequiresPostgresFact]
    public async Task Base_de_datos_impide_modificar_borrar_y_asientos_descuadrados()
    {
        await LoadChart();
        var e = await Post("2026-12-01", Dr("101", 10), Cr("501", 10));
        await using var conn = new NpgsqlConnection(TenantConn);
        await conn.OpenAsync();
        foreach (var sql in new[] { "update accounting.journal_entries set description = 'x'", "delete from accounting.journal_lines", "truncate accounting.journal_entries cascade", "update accounting.journal_lines set debit = 99 where debit > 0" })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        }

        // Insertar directamente un asiento descuadrado falla al confirmar.
        await using var tx = await conn.BeginTransactionAsync();
        var id = Guid.NewGuid();
        await new NpgsqlCommand($"insert into accounting.journal_entries(id, number, entry_date, year, month, description) values ('{id}', 'X-1', '2026-12-01', 2026, 12, 'x')", conn, tx).ExecuteNonQueryAsync();
        await new NpgsqlCommand($"insert into accounting.journal_lines(entry_id, line_no, account_code, debit) values ('{id}', 1, '101', 5)", conn, tx).ExecuteNonQueryAsync()
            .ContinueWith(_ => { });
        await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
        Assert.NotNull(await Admin.GetFromJsonAsync<JournalEntryDto>($"/api/accounting/entries/{e.Id}"));
    }

    [RequiresPostgresFact]
    public async Task Contra_asiento_invierte_y_solo_se_puede_hacer_una_vez()
    {
        await LoadChart();
        var e = await Post("2026-12-01", Dr("101", 100), Cr("70121", 100));
        var rev = await Admin.PostAsJsonAsync($"/api/accounting/entries/{e.Id}/reverse", new ReverseEntryRequest(new DateOnly(2026, 12, 2), "Error de digitación"));
        Assert.Equal(HttpStatusCode.Created, rev.StatusCode);
        var r = (await rev.Content.ReadFromJsonAsync<JournalEntryDto>())!;
        Assert.Equal(e.Id, r.ReversesId);
        Assert.Equal((100m, 0m), (r.Lines.Single(l => l.AccountCode == "70121").Debit, r.Lines.Single(l => l.AccountCode == "70121").Credit));
        Assert.Contains("Error de digitación", r.Description);
        Assert.True((await Admin.GetFromJsonAsync<JournalEntryDto>($"/api/accounting/entries/{e.Id}"))!.IsReversed);

        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/accounting/entries/{e.Id}/reverse", new ReverseEntryRequest(null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Admin.PostAsJsonAsync($"/api/accounting/entries/{r.Id}/reverse", new ReverseEntryRequest(null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.PostAsJsonAsync($"/api/accounting/entries/{Guid.NewGuid()}/reverse", new ReverseEntryRequest(null, null))).StatusCode);

        var tb = (await Admin.GetFromJsonAsync<TrialBalanceDto>("/api/accounting/reports/trial-balance?from=2026-12-01&to=2026-12-31"))!;
        Assert.Equal(tb.TotalDebit, tb.TotalCredit);
        Assert.All(tb.Rows, row => Assert.Equal(0m, row.BalanceDebit + row.BalanceCredit));   // la reversa deja todo en cero
    }

    [RequiresPostgresFact]
    public async Task Mayor_con_saldo_acumulado_y_balance_de_comprobacion()
    {
        await LoadChart();
        await Post("2026-12-01", Dr("101", 1000), Cr("501", 1000));
        await Post("2026-12-05", Dr("6011", 200), Cr("101", 200));
        await Post("2026-12-06", Dr("101", 50), Cr("70121", 50));

        var l = (await Admin.GetFromJsonAsync<LedgerDto>("/api/accounting/reports/ledger?account=101&from=2026-12-01&to=2026-12-31"))!;
        Assert.Equal(0m, l.OpeningBalance);
        Assert.Equal([1000m, 800m, 850m], l.Rows.Select(x => x.Balance));
        Assert.Equal(850m, l.ClosingBalance);

        var later = (await Admin.GetFromJsonAsync<LedgerDto>("/api/accounting/reports/ledger?account=101&from=2026-12-05&to=2026-12-31"))!;
        Assert.Equal(1000m, later.OpeningBalance);
        Assert.Equal(850m, later.ClosingBalance);

        // la cuenta de 2 dígitos incluye a sus subcuentas; una de naturaleza acreedora crece por el haber
        Assert.Equal(850m, (await Admin.GetFromJsonAsync<LedgerDto>("/api/accounting/reports/ledger?account=10&from=2026-12-01&to=2026-12-31"))!.ClosingBalance);
        Assert.Equal(1000m, (await Admin.GetFromJsonAsync<LedgerDto>("/api/accounting/reports/ledger?account=501&from=2026-12-01&to=2026-12-31"))!.ClosingBalance);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.GetAsync("/api/accounting/reports/ledger?account=88&from=2026-12-01&to=2026-12-31")).StatusCode);

        var tb = (await Admin.GetFromJsonAsync<TrialBalanceDto>("/api/accounting/reports/trial-balance?from=2026-12-01&to=2026-12-31"))!;
        Assert.Equal((1250m, 1250m), (tb.TotalDebit, tb.TotalCredit));
        Assert.Equal(850m, tb.Rows.Single(x => x.AccountCode == "101").BalanceDebit);
        Assert.Equal(1000m, tb.Rows.Single(x => x.AccountCode == "501").BalanceCredit);
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.GetAsync("/api/accounting/reports/trial-balance?from=2026-12-31&to=2026-12-01")).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Estados_financieros_cuadran_con_la_ecuacion_contable()
    {
        await LoadChart();
        await Post("2026-12-01", Dr("101", 1000), Cr("501", 1000));     // aporte de capital
        await Post("2026-12-02", Dr("1212", 590), Cr("70121", 500), Cr("40111", 90));   // venta con IGV
        await Post("2026-12-03", Dr("631", 120), Cr("101", 120));       // gasto
        await Post("2026-12-04", Dr("101", 40), Cr("1212", 40));         // cobranza parcial

        var inc = (await Admin.GetFromJsonAsync<IncomeStatementDto>("/api/accounting/reports/income-statement?from=2026-12-01&to=2026-12-31"))!;
        Assert.Equal((500m, 120m, 380m), (inc.Income.Total, inc.Expenses.Total, inc.NetResult));

        var bs = (await Admin.GetFromJsonAsync<BalanceSheetDto>("/api/accounting/reports/balance-sheet?asOf=2026-12-31"))!;
        Assert.Equal(1000m - 120m + 40m + 590m - 40m, bs.TotalAssets);
        Assert.Equal(90m, bs.Liabilities.Total);
        Assert.Equal(1000m, bs.Equity.Total);
        Assert.Equal(380m, bs.PeriodResult);
        Assert.Equal(bs.TotalAssets, bs.TotalLiabilitiesAndEquity);     // activo = pasivo + patrimonio + resultado

        var early = (await Admin.GetFromJsonAsync<BalanceSheetDto>("/api/accounting/reports/balance-sheet?asOf=2026-12-01"))!;
        Assert.Equal((1000m, 1000m, 0m), (early.TotalAssets, early.TotalLiabilitiesAndEquity, early.PeriodResult));
        Assert.Equal(HttpStatusCode.BadRequest, (await Admin.GetAsync("/api/accounting/reports/income-statement?from=2026-12-31&to=2026-12-01")).StatusCode);
    }

    [RequiresPostgresFact]
    public async Task Numeracion_sin_huecos_con_registros_concurrentes()
    {
        await LoadChart();
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Post("2026-12-01", Dr("101", i + 1), Cr("501", i + 1))));
        Assert.Equal(Enumerable.Range(1, 12).Select(i => $"AS-{i:00000000}"), results.Select(r => r.Number).Order());
    }

    [RequiresPostgresFact]
    public async Task Permisos_por_modulo_y_auditoria()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync("/api/accounting/accounts")).StatusCode);
        Assert.Contains(AccountingPermissions.EntriesPost, (await Admin.GetFromJsonAsync<string[]>("/api/permissions"))!);

        // Un rol de solo lectura no puede registrar asientos ni administrar cuentas
        await Admin.PostAsJsonAsync("/api/roles", new SaveRoleRequest("lector", "Lector", [AccountingPermissions.EntriesRead, AccountingPermissions.AccountsRead]));
        await Admin.PostAsJsonAsync("/api/users", new CreateUserRequest("lectora", "Lectora", null, "Clave-Segura-67890", ["lector"]));
        var login = (await (await Factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest("acc", "lectora", "Clave-Segura-67890"))).Content.ReadFromJsonAsync<TokenResponse>())!;
        var reader = Factory.CreateClient();
        reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/accounting/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/accounting/entries", Entry("2026-12-01", Dr("101", 1), Cr("501", 1)))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync("/api/accounting/accounts/load-template", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/accounting/reports/trial-balance?from=2026-12-01&to=2026-12-31")).StatusCode);

        await LoadChart();
        var e = await Post("2026-12-01", Dr("101", 5), Cr("501", 5));
        var audit = (await Admin.GetFromJsonAsync<AuditEntryDto[]>("/api/audit?take=100"))!;
        Assert.Contains(audit, a => a.Action == "account.load_template");
        Assert.Contains(audit, a => a.Action == "journal.post" && a.EntityId == e.Id.ToString() && a.Username == "admin");
    }
}
