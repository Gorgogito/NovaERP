using System.Data.Common;
using Npgsql;
using NovaERP.Modules.Platform.Contracts;

namespace NovaERP.Modules.Platform.Settings;

internal sealed class NumberSeriesService : INumberSeries
{
    public async Task EnsureAsync(DbConnection connection, DbTransaction transaction, string documentType, string seriesCode, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("insert into platform.number_series(id, document_type, code) values (@id, @t, @c) on conflict (document_type, code) do nothing",
            (NpgsqlConnection)connection, (NpgsqlTransaction)transaction);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid()); cmd.Parameters.AddWithValue("t", documentType); cmd.Parameters.AddWithValue("c", seriesCode);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IssuedNumber> NextAsync(DbConnection connection, DbTransaction transaction, string documentType, string seriesCode, CancellationToken ct = default)
    {
        // Una sola sentencia atómica: toma el número actual y avanza. El bloqueo de fila dura hasta el fin de la transacción.
        await using var cmd = new NpgsqlCommand("""
            update platform.number_series set next_number = next_number + 1
            where document_type = @t and code = @c and is_active
            returning next_number - 1, padding
            """, (NpgsqlConnection)connection, (NpgsqlTransaction)transaction);
        cmd.Parameters.AddWithValue("t", documentType);
        cmd.Parameters.AddWithValue("c", seriesCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct))
            throw new InvalidOperationException($"La serie '{seriesCode}' para '{documentType}' no existe o está inactiva.");
        var number = r.GetInt64(0);
        return new IssuedNumber(seriesCode, number, $"{seriesCode}-{number.ToString().PadLeft(r.GetInt32(1), '0')}");
    }
}

internal static class SettingsStore
{
    private static NpgsqlCommand Cmd(NpgsqlConnection c, string sql, NpgsqlTransaction? tx = null)
        => new(sql, c, tx);

    // ---- monedas ----
    public static async Task<IReadOnlyList<CurrencyDto>> CurrenciesAsync(NpgsqlConnection c, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "select code, name, symbol, decimals, is_local, is_active from platform.currencies order by is_local desc, code");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<CurrencyDto>();
        while (await r.ReadAsync(ct)) l.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetBoolean(4), r.GetBoolean(5)));
        return l;
    }

    public static async Task<bool> CurrencyExistsAsync(NpgsqlConnection c, string code, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "select exists (select 1 from platform.currencies where code = @c)");
        cmd.Parameters.AddWithValue("c", code);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public static async Task<bool> IsLocalAsync(NpgsqlConnection c, string code, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "select coalesce((select is_local from platform.currencies where code = @c), false)");
        cmd.Parameters.AddWithValue("c", code);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public static async Task InsertCurrencyAsync(NpgsqlConnection c, NpgsqlTransaction tx, SaveCurrencyRequest r, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "insert into platform.currencies(code, name, symbol, decimals, is_active) values (@c, @n, @s, @d, @a)", tx);
        cmd.Parameters.AddWithValue("c", r.Code); cmd.Parameters.AddWithValue("n", r.Name.Trim());
        cmd.Parameters.AddWithValue("s", r.Symbol.Trim()); cmd.Parameters.AddWithValue("d", r.Decimals); cmd.Parameters.AddWithValue("a", r.IsActive);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>La moneda local no puede desactivarse. Devuelve filas afectadas.</summary>
    public static async Task<int> UpdateCurrencyAsync(NpgsqlConnection c, NpgsqlTransaction tx, string code, SaveCurrencyRequest r, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "update platform.currencies set name = @n, symbol = @s, decimals = @d, is_active = (@a or is_local) where code = @c", tx);
        cmd.Parameters.AddWithValue("c", code); cmd.Parameters.AddWithValue("n", r.Name.Trim());
        cmd.Parameters.AddWithValue("s", r.Symbol.Trim()); cmd.Parameters.AddWithValue("d", r.Decimals); cmd.Parameters.AddWithValue("a", r.IsActive);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---- tipos de cambio ----
    public static async Task UpsertRateAsync(NpgsqlConnection c, NpgsqlTransaction tx, SaveExchangeRateRequest r, CancellationToken ct)
    {
        await using var cmd = Cmd(c, """
            insert into platform.exchange_rates(currency_code, rate_date, buy, sell, source) values (@c, @d, @b, @s, @src)
            on conflict (currency_code, rate_date) do update set buy = excluded.buy, sell = excluded.sell, source = excluded.source
            """, tx);
        cmd.Parameters.AddWithValue("c", r.CurrencyCode); cmd.Parameters.AddWithValue("d", r.RateDate);
        cmd.Parameters.AddWithValue("b", r.Buy); cmd.Parameters.AddWithValue("s", r.Sell);
        cmd.Parameters.AddWithValue("src", string.IsNullOrWhiteSpace(r.Source) ? "manual" : r.Source.Trim());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task<IReadOnlyList<ExchangeRateDto>> RatesAsync(NpgsqlConnection c, string? currency, DateOnly? from, DateOnly? to, int take, CancellationToken ct)
    {
        await using var cmd = Cmd(c, """
            select currency_code, rate_date, buy, sell, source from platform.exchange_rates
            where (@c::text is null or currency_code = @c::text) and (@f::date is null or rate_date >= @f::date) and (@t::date is null or rate_date <= @t::date)
            order by rate_date desc, currency_code limit @take
            """);
        cmd.Parameters.AddWithValue("c", (object?)currency ?? DBNull.Value);
        cmd.Parameters.AddWithValue("f", (object?)from ?? DBNull.Value);
        cmd.Parameters.AddWithValue("t", (object?)to ?? DBNull.Value);
        cmd.Parameters.AddWithValue("take", Math.Clamp(take, 1, 1000));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<ExchangeRateDto>();
        while (await r.ReadAsync(ct)) l.Add(new(r.GetString(0), DateOnly.FromDateTime(r.GetDateTime(1)), r.GetDecimal(2), r.GetDecimal(3), r.GetString(4)));
        return l;
    }

    /// <summary>Último tipo de cambio vigente a la fecha (el más reciente con fecha &lt;= dada).</summary>
    public static async Task<ExchangeRateDto?> RateOnAsync(NpgsqlConnection c, string currency, DateOnly date, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "select currency_code, rate_date, buy, sell, source from platform.exchange_rates where currency_code = @c and rate_date <= @d order by rate_date desc limit 1");
        cmd.Parameters.AddWithValue("c", currency); cmd.Parameters.AddWithValue("d", date);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetString(0), DateOnly.FromDateTime(r.GetDateTime(1)), r.GetDecimal(2), r.GetDecimal(3), r.GetString(4)) : null;
    }

    // ---- series ----
    private static NumberSeriesDto ReadSeries(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt32(4), r.GetBoolean(5));

    public static async Task<IReadOnlyList<NumberSeriesDto>> SeriesAsync(NpgsqlConnection c, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "select id, document_type, code, next_number, padding, is_active from platform.number_series order by document_type, code");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<NumberSeriesDto>();
        while (await r.ReadAsync(ct)) l.Add(ReadSeries(r));
        return l;
    }

    public static async Task InsertSeriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CreateNumberSeriesRequest r, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "insert into platform.number_series(id, document_type, code, next_number, padding) values (@id, @t, @c, @n, @p)", tx);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("t", r.DocumentType); cmd.Parameters.AddWithValue("c", r.Code);
        cmd.Parameters.AddWithValue("n", r.StartNumber); cmd.Parameters.AddWithValue("p", r.Padding ?? 8);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>El contador solo puede avanzar (retroceder podría repetir números ya emitidos).</summary>
    public static async Task<(bool Found, bool Applied)> UpdateSeriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, UpdateNumberSeriesRequest r, CancellationToken ct)
    {
        await using var cur = Cmd(c, "select next_number from platform.number_series where id = @id for update", tx);
        cur.Parameters.AddWithValue("id", id);
        if (await cur.ExecuteScalarAsync(ct) is not long current) return (false, false);
        if (r.NextNumber < current) return (true, false);
        await using var cmd = Cmd(c, "update platform.number_series set next_number = @n, is_active = @a where id = @id", tx);
        cmd.Parameters.AddWithValue("n", r.NextNumber); cmd.Parameters.AddWithValue("a", r.IsActive); cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync(ct);
        return (true, true);
    }

    public static async Task<NumberSeriesDto?> GetSeriesAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
        => (await SeriesAsync(c, ct)).FirstOrDefault(s => s.Id == id);

    // ---- parámetros ----
    public static async Task<bool> InsertParameterAsync(NpgsqlConnection c, NpgsqlTransaction tx, SaveParameterRequest r, Guid? by, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "insert into platform.parameters(key, valid_from, value, source, created_by) values (@k, @d, @v, @s, @u) on conflict do nothing", tx);
        cmd.Parameters.AddWithValue("k", r.Key); cmd.Parameters.AddWithValue("d", r.ValidFrom);
        cmd.Parameters.AddWithValue("v", r.Value.Trim()); cmd.Parameters.AddWithValue("s", r.Source.Trim());
        cmd.Parameters.AddWithValue("u", (object?)by ?? DBNull.Value);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public static async Task<IReadOnlyList<ParameterDto>> ParametersAsync(NpgsqlConnection c, string? key, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "select key, valid_from, value, source from platform.parameters where (@k::text is null or key = @k::text) order by key, valid_from desc");
        cmd.Parameters.AddWithValue("k", (object?)key ?? DBNull.Value);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<ParameterDto>();
        while (await r.ReadAsync(ct)) l.Add(new(r.GetString(0), DateOnly.FromDateTime(r.GetDateTime(1)), r.GetString(2), r.GetString(3)));
        return l;
    }

    public static async Task<ParameterDto?> ParameterOnAsync(NpgsqlConnection c, string key, DateOnly date, CancellationToken ct)
    {
        await using var cmd = Cmd(c, "select key, valid_from, value, source from platform.parameters where key = @k and valid_from <= @d order by valid_from desc limit 1");
        cmd.Parameters.AddWithValue("k", key); cmd.Parameters.AddWithValue("d", date);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetString(0), DateOnly.FromDateTime(r.GetDateTime(1)), r.GetString(2), r.GetString(3)) : null;
    }
}

internal sealed class ExchangeRates : NovaERP.Modules.Platform.Contracts.IExchangeRates
{
    public Task<ExchangeRateDto?> OnAsync(System.Data.Common.DbConnection connection, string currency, DateOnly date, CancellationToken ct = default) =>
        SettingsStore.RateOnAsync((NpgsqlConnection)connection, currency, date, ct);
}
