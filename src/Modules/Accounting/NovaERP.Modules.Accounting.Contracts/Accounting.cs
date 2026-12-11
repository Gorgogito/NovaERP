using Npgsql;

namespace NovaERP.Modules.Accounting.Contracts;

public static class AccountingPermissions
{
    public const string AccountsRead = "accounting.accounts.read";
    public const string AccountsManage = "accounting.accounts.manage";
    public const string EntriesRead = "accounting.entries.read";
    public const string EntriesPost = "accounting.entries.post";
    public const string PeriodsManage = "accounting.periods.manage";
    public const string ReportsRead = "accounting.reports.read";

    public static readonly IReadOnlyList<string> All = [AccountsRead, AccountsManage, EntriesRead, EntriesPost, PeriodsManage, ReportsRead];
}

// ---- Plan de cuentas ----
public sealed record AccountDto(string Code, string Name, string Nature, bool IsPosting, bool IsActive);
public sealed record CreateAccountRequest(string Code, string Name, string Nature, bool IsPosting);
public sealed record UpdateAccountRequest(string Name, bool IsActive);
public sealed record LoadTemplateResult(int Added, int Skipped);

// ---- Periodos ----
public sealed record PeriodDto(int Year, int Month, string Status);

// ---- Asientos ----
/// <summary>Tercero y comprobante que sustentan una línea; los exigen el Libro Diario y el Mayor electrónicos.</summary>
/// <param name="PartyDocType">Catálogo 06 de SUNAT (documento de identidad del tercero).</param>
/// <param name="DocType">Tabla 10 de SUNAT (tipo de comprobante); "00" = otros.</param>
public sealed record JournalDocument(string? PartyDocType, string? PartyDocNumber, string DocType, string? Series, string? Number, DateOnly? IssueDate = null, DateOnly? DueDate = null)
{
    /// <summary>Separa un número "F001-00000001" en serie y correlativo.</summary>
    public static JournalDocument For(string? partyDocType, string? partyDocNumber, string docType, string number, DateOnly? issueDate = null, DateOnly? dueDate = null)
    {
        var cut = number.IndexOf('-', StringComparison.Ordinal);
        return new(partyDocType, partyDocNumber, docType, cut > 0 ? number[..cut] : null, cut > 0 ? number[(cut + 1)..] : number, issueDate, dueDate);
    }
}
public sealed record JournalLineDraft(string AccountCode, decimal Debit, decimal Credit, string? Description = null,
                                      string? ForeignCurrency = null, decimal? ForeignAmount = null, JournalDocument? Document = null);
public static class JournalKinds { public const string Opening = "opening", Movement = "movement", Closing = "closing"; }
/// <param name="Document">Se aplica a las líneas que no indiquen el suyo.</param>
public sealed record JournalEntryDraft(DateOnly Date, string Description, string SourceType, string? SourceRef, IReadOnlyList<JournalLineDraft> Lines,
                                       JournalDocument? Document = null, string Kind = JournalKinds.Movement);
public sealed record PostedEntry(Guid Id, string Number);
public sealed record PostResult(PostedEntry? Entry, string? Error) { public bool Ok => Entry is not null; }

public sealed record CreateEntryRequest(DateOnly Date, string Description, string? Reference, IReadOnlyList<JournalLineDraft> Lines);
public sealed record ReverseEntryRequest(DateOnly? Date, string? Reason);
public sealed record JournalLineDto(int LineNo, string AccountCode, string AccountName, decimal Debit, decimal Credit, string? Description, string? ForeignCurrency, decimal? ForeignAmount, JournalDocument? Document = null);
public sealed record JournalEntryDto(Guid Id, string Number, DateOnly Date, string Description, string SourceType, string? SourceRef,
                                     Guid? ReversesId, bool IsReversed, decimal TotalDebit, decimal TotalCredit, IReadOnlyList<JournalLineDto> Lines);
public sealed record JournalEntrySummary(Guid Id, string Number, DateOnly Date, string Description, string SourceType, decimal Total, bool IsReversed);

// ---- Reportes ----
public sealed record LedgerRow(DateOnly Date, string EntryNumber, Guid EntryId, string Description, decimal Debit, decimal Credit, decimal Balance);
public sealed record LedgerDto(string AccountCode, string AccountName, string Nature, decimal OpeningBalance, IReadOnlyList<LedgerRow> Rows, decimal ClosingBalance);
public sealed record TrialBalanceRow(string AccountCode, string AccountName, decimal Debit, decimal Credit, decimal BalanceDebit, decimal BalanceCredit);
public sealed record TrialBalanceDto(DateOnly From, DateOnly To, IReadOnlyList<TrialBalanceRow> Rows, decimal TotalDebit, decimal TotalCredit);

public sealed record StatementLine(string AccountCode, string AccountName, decimal Amount);
public sealed record StatementSection(string Title, IReadOnlyList<StatementLine> Lines, decimal Total);
/// <summary>Estado de situación por elementos del PCGE (1-3 activo, 4 pasivo, 5 patrimonio). Formato de trabajo, no el oficial de SUNAT/SMV.</summary>
public sealed record BalanceSheetDto(DateOnly AsOf, StatementSection Assets, StatementSection Liabilities, StatementSection Equity, decimal PeriodResult, decimal TotalAssets, decimal TotalLiabilitiesAndEquity);
/// <summary>Resultados por naturaleza (cuentas 6 gastos y 7 ingresos) del rango.</summary>
public sealed record IncomeStatementDto(DateOnly From, DateOnly To, StatementSection Income, StatementSection Expenses, decimal NetResult);

/// <summary>
/// Puerto para que otros módulos (ventas, compras, planilla…) generen asientos. Se invoca con la conexión y la
/// transacción del documento de origen: el asiento y el documento se confirman o se revierten juntos.
/// </summary>
public interface IJournalPosting
{
    Task<PostResult> PostAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, JournalEntryDraft draft, Guid? userId, CancellationToken ct = default);
    /// <summary>Contra-asiento de un asiento ya registrado (p. ej. al anular su documento).</summary>
    Task<PostResult> ReverseAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid entryId, DateOnly date, string? reason, Guid? userId, CancellationToken ct = default);
    /// <summary>Registra otra vez las líneas de un asiento para el documento que reemplaza al suyo (mismas cuentas e importes).</summary>
    Task<PostResult> RepeatAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid entryId, EntryRepeat repeat, Guid? userId, CancellationToken ct = default);
}

/// <param name="OldNumber">Número que se sustituye por <paramref name="SourceRef"/> en las glosas de las líneas.</param>
public sealed record EntryRepeat(DateOnly Date, string Description, string SourceRef, string OldNumber, JournalDocument Document);

public sealed record BookJournalLine(string EntryNumber, string Kind, DateOnly EntryDate, string EntryDescription, int LineNo, string AccountCode, decimal Debit, decimal Credit,
    string? Description, string? PartyDocType, string? PartyDocNumber, string? DocType, string? Series, string? Number, DateOnly? IssueDate, DateOnly? DueDate);
public sealed record BookAccount(string Code, string Name);
/// <summary>Lectura de la contabilidad para los libros electrónicos.</summary>
public interface IAccountingBooks
{
    Task<IReadOnlyList<BookJournalLine>> LinesAsync(Npgsql.NpgsqlConnection c, int year, int month, CancellationToken ct = default);
    Task<IReadOnlyList<BookAccount>> AccountsAsync(Npgsql.NpgsqlConnection c, CancellationToken ct = default);
    Task<bool> IsPeriodClosedAsync(Npgsql.NpgsqlConnection c, int year, int month, CancellationToken ct = default);
    /// <summary>Si la cuenta admite asientos; null si no existe.</summary>
    Task<bool?> IsPostingAsync(Npgsql.NpgsqlConnection c, string code, CancellationToken ct = default);
    /// <summary>Número del contra-asiento de cada asiento revertido.</summary>
    Task<IReadOnlyDictionary<string, string>> ReversalNumbersAsync(Npgsql.NpgsqlConnection c, IReadOnlyCollection<string> numbers, CancellationToken ct = default);
}

/// <summary>
/// Subcuentas del IGV. Las empresas con el plan anterior tienen la 4011 como cuenta de detalle y siguen usándola para todo.
/// </summary>
/// <summary>Documentos en moneda extranjera: el diario se lleva en soles y cada línea conserva el importe original.</summary>
public static class ForeignCurrencies
{
    public const string Local = "PEN";
    public static decimal ToLocal(decimal amount, decimal rate) => decimal.Round(amount * rate, 2, MidpointRounding.AwayFromZero);

    /// <summary>Convierte líneas en moneda del documento; los céntimos de redondeo van a la línea indicada (no a la del tercero).</summary>
    public static List<JournalLineDraft> ToLocal(IReadOnlyList<JournalLineDraft> lines, string currency, decimal rate, int balancing)
    {
        if (currency == Local) return [.. lines];
        var result = lines.Select(l => l with { Debit = ToLocal(l.Debit, rate), Credit = ToLocal(l.Credit, rate), ForeignCurrency = currency, ForeignAmount = l.Debit + l.Credit }).ToList();
        var difference = result.Sum(l => l.Debit) - result.Sum(l => l.Credit);
        if (difference != 0)
            result[balancing] = result[balancing].Debit != 0 ? result[balancing] with { Debit = result[balancing].Debit - difference } : result[balancing] with { Credit = result[balancing].Credit + difference };
        return result;
    }
}

public static class IgvAccounts
{
    /// <summary>Diferencia de cambio: 776 y 676, o 77 y 67 en empresas cuyo plan no las desagrega.</summary>
    public static async Task<string> ExchangeAccountAsync(this IAccountingBooks books, Npgsql.NpgsqlConnection c, bool gain, CancellationToken ct = default)
    {
        var parent = gain ? "77" : "67";
        return await books.IsPostingAsync(c, parent, ct) == true ? parent : gain ? "776" : "676";
    }

    /// <summary>Cuenta de detalle que sugiere la plantilla bajo cada cuenta general.</summary>
    private static readonly Dictionary<string, string> Detail = new()
    {
        ["121"] = "1212", ["201"] = "20111", ["601"] = "6011", ["611"] = "6111", ["691"] = "69121", ["701"] = "70121", ["77"] = "772",
    };

    /// <summary>La cuenta indicada si admite asientos (empresas con el plan anterior); si no, su subcuenta de la plantilla.</summary>
    public static async Task<string> DetailAsync(this IAccountingBooks books, Npgsql.NpgsqlConnection c, string account, CancellationToken ct = default) =>
        Detail.TryGetValue(account, out var child) && await books.IsPostingAsync(c, account, ct) != true ? child : account;

    public const string Parent = "4011", Own = "40111", Perception = "40113", Retention = "40114";

    public static async Task<string> ResolveAsync(this IAccountingBooks books, Npgsql.NpgsqlConnection c, string subaccount, CancellationToken ct = default) =>
        await books.IsPostingAsync(c, Parent, ct) == true ? Parent : subaccount;
}

/// <summary>Lo implementa un módulo que no permite cerrar un mes con documentos por regularizar. Devuelve el motivo de cada impedimento.</summary>
public interface IPeriodCloseGuard
{
    Task<IReadOnlyList<string>> BlockersAsync(NpgsqlConnection c, int year, int month, CancellationToken ct = default);
}

public sealed record DestinationShare(string TargetCode, decimal Percent);
/// <summary>Reparto de las cuentas de gasto que empiezan con un prefijo (p. ej. 63) entre cuentas de la clase 9.</summary>
public sealed record DestinationRule(string SourcePrefix, IReadOnlyList<DestinationShare> Shares);
public sealed record DestinationResult(Guid EntryId, string Number, decimal Amount);
