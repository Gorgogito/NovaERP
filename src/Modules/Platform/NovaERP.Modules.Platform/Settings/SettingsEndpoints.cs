using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Platform.Audit;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Platform.Identity;
using NovaERP.Modules.Platform.Tenancy;

namespace NovaERP.Modules.Platform.Settings;

internal static partial class SettingsEndpoints
{
    private const string PgUnique = "23505";
    private static IResult Bad(string m) => IdentityEndpoints.Problem(400, m);

    [GeneratedRegex("^[A-Z]{3}$")] private static partial Regex CurrencyCode();
    [GeneratedRegex("^[a-z][a-z0-9_.]{1,49}$")] private static partial Regex DocType();
    [GeneratedRegex("^[A-Z0-9]{1,10}$")] private static partial Regex SeriesCode();
    [GeneratedRegex("^[a-z][a-z0-9_.]{2,79}$")] private static partial Regex ParamKey();

    public static void Map(IEndpointRouteBuilder app)
    {
        const string Read = PlatformPermissions.SettingsRead, Manage = PlatformPermissions.SettingsManage;

        // ---------- monedas ----------
        app.MapGet("/api/currencies", (HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c => Results.Ok(await SettingsStore.CurrenciesAsync(c, ctx.RequestAborted)))).RequireAuthorization(Read);

        app.MapPost("/api/currencies", (SaveCurrencyRequest r, HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                if (ValidateCurrency(r) is { } why) return Bad(why);
                await using var tx = await c.BeginTransactionAsync(ctx.RequestAborted);
                try { await SettingsStore.InsertCurrencyAsync(c, tx, r, ctx.RequestAborted); }
                catch (PostgresException e) when (e.SqlState == PgUnique) { return IdentityEndpoints.Problem(409, "La moneda ya existe."); }
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "currency.create", "currency", r.Code, new { r.Name, r.Symbol, r.Decimals }, ctx.RequestAborted);
                await tx.CommitAsync(ctx.RequestAborted);
                return Results.Created($"/api/currencies/{r.Code}", (await SettingsStore.CurrenciesAsync(c, ctx.RequestAborted)).First(x => x.Code == r.Code));
            })).RequireAuthorization(Manage);

        app.MapPut("/api/currencies/{code}", (string code, SaveCurrencyRequest r, HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                if (!CurrencyCode().IsMatch(code)) return Bad("Código de moneda inválido.");
                if (ValidateCurrency(r with { Code = code }) is { } why) return Bad(why);
                await using var tx = await c.BeginTransactionAsync(ctx.RequestAborted);
                if (await SettingsStore.UpdateCurrencyAsync(c, tx, code, r, ctx.RequestAborted) == 0) return Results.NotFound();
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "currency.update", "currency", code, new { r.Name, r.Symbol, r.Decimals, r.IsActive }, ctx.RequestAborted);
                await tx.CommitAsync(ctx.RequestAborted);
                return Results.Ok((await SettingsStore.CurrenciesAsync(c, ctx.RequestAborted)).First(x => x.Code == code));
            })).RequireAuthorization(Manage);

        // ---------- tipos de cambio ----------
        app.MapGet("/api/exchange-rates", (HttpContext ctx, TenantConnections tc, string? currency, DateOnly? from, DateOnly? to, int? take) =>
            IdentityEndpoints.Db(ctx, tc, async c => Results.Ok(await SettingsStore.RatesAsync(c, currency, from, to, take ?? 100, ctx.RequestAborted)))).RequireAuthorization(Read);

        // Último tipo de cambio vigente a una fecha (la fecha es obligatoria para evitar ambigüedad de zona horaria).
        app.MapGet("/api/exchange-rates/lookup", (HttpContext ctx, TenantConnections tc, string currency, DateOnly date) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                if (!CurrencyCode().IsMatch(currency)) return Bad("Moneda inválida.");
                if (await SettingsStore.IsLocalAsync(c, currency, ctx.RequestAborted)) return Results.Ok(new ExchangeRateDto(currency, date, 1m, 1m, "local"));
                var rate = await SettingsStore.RateOnAsync(c, currency, date, ctx.RequestAborted);
                return rate is null ? Results.NotFound() : Results.Ok(rate);
            })).RequireAuthorization(Read);

        app.MapPut("/api/exchange-rates", (SaveExchangeRateRequest r, HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                if (r.Buy is <= 0 or > 1_000_000 || r.Sell is <= 0 or > 1_000_000) return Bad("Los tipos de cambio deben ser positivos.");
                if (r.RateDate > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2))) return Bad("La fecha del tipo de cambio es demasiado futura.");
                if (!CurrencyCode().IsMatch(r.CurrencyCode ?? "") || !await SettingsStore.CurrencyExistsAsync(c, r.CurrencyCode!, ctx.RequestAborted)) return Bad("Moneda inexistente.");
                if (await SettingsStore.IsLocalAsync(c, r.CurrencyCode!, ctx.RequestAborted)) return Bad("La moneda local no tiene tipo de cambio.");
                await using var tx = await c.BeginTransactionAsync(ctx.RequestAborted);
                await SettingsStore.UpsertRateAsync(c, tx, r, ctx.RequestAborted);
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "exchange_rate.save", "currency", r.CurrencyCode, new { date = r.RateDate, r.Buy, r.Sell, source = r.Source ?? "manual" }, ctx.RequestAborted);
                await tx.CommitAsync(ctx.RequestAborted);
                return Results.Ok(await SettingsStore.RateOnAsync(c, r.CurrencyCode!, r.RateDate, ctx.RequestAborted));
            })).RequireAuthorization(Manage);

        // ---------- series de numeración ----------
        app.MapGet("/api/number-series", (HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c => Results.Ok(await SettingsStore.SeriesAsync(c, ctx.RequestAborted)))).RequireAuthorization(Read);

        app.MapPost("/api/number-series", (CreateNumberSeriesRequest r, HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                if (!DocType().IsMatch(r.DocumentType ?? "")) return Bad("Tipo de documento inválido (minúsculas, dígitos, punto y guion bajo).");
                if (!SeriesCode().IsMatch(r.Code ?? "")) return Bad("Código de serie inválido (1 a 10 caracteres A-Z 0-9).");
                if (r.StartNumber < 1) return Bad("El número inicial debe ser 1 o mayor.");
                if (r.Padding is < 1 or > 12) return Bad("El relleno debe estar entre 1 y 12.");
                var id = Guid.NewGuid();
                await using var tx = await c.BeginTransactionAsync(ctx.RequestAborted);
                try { await SettingsStore.InsertSeriesAsync(c, tx, id, r, ctx.RequestAborted); }
                catch (PostgresException e) when (e.SqlState == PgUnique) { return IdentityEndpoints.Problem(409, "Ya existe esa serie para ese tipo de documento."); }
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "series.create", "number_series", id.ToString(), new { r.DocumentType, r.Code, r.StartNumber }, ctx.RequestAborted);
                await tx.CommitAsync(ctx.RequestAborted);
                return Results.Created($"/api/number-series/{id}", await SettingsStore.GetSeriesAsync(c, id, ctx.RequestAborted));
            })).RequireAuthorization(Manage);

        app.MapPut("/api/number-series/{id:guid}", (Guid id, UpdateNumberSeriesRequest r, HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                if (r.NextNumber < 1) return Bad("El número debe ser 1 o mayor.");
                await using var tx = await c.BeginTransactionAsync(ctx.RequestAborted);
                var (found, applied) = await SettingsStore.UpdateSeriesAsync(c, tx, id, r, ctx.RequestAborted);
                if (!found) return Results.NotFound();
                if (!applied) return IdentityEndpoints.Problem(409, "El contador de una serie no puede retroceder (se repetirían números ya emitidos).");
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "series.update", "number_series", id.ToString(), new { r.NextNumber, r.IsActive }, ctx.RequestAborted);
                await tx.CommitAsync(ctx.RequestAborted);
                return Results.Ok(await SettingsStore.GetSeriesAsync(c, id, ctx.RequestAborted));
            })).RequireAuthorization(Manage);

        TaxRegistryEndpoints.Map(app, Read, Manage);

        // ---------- parámetros con vigencia ----------
        app.MapGet("/api/parameters", (HttpContext ctx, TenantConnections tc, string? key) =>
            IdentityEndpoints.Db(ctx, tc, async c => Results.Ok(await SettingsStore.ParametersAsync(c, key, ctx.RequestAborted)))).RequireAuthorization(Read);

        app.MapGet("/api/parameters/lookup", (HttpContext ctx, TenantConnections tc, string key, DateOnly date) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                var p = await SettingsStore.ParameterOnAsync(c, key, date, ctx.RequestAborted);
                return p is null ? Results.NotFound() : Results.Ok(p);
            })).RequireAuthorization(Read);

        app.MapPost("/api/parameters", (SaveParameterRequest r, HttpContext ctx, TenantConnections tc) =>
            IdentityEndpoints.Db(ctx, tc, async c =>
            {
                if (!ParamKey().IsMatch(r.Key ?? "")) return Bad("Clave de parámetro inválida (minúsculas, dígitos, punto y guion bajo; 3 a 80).");
                if (string.IsNullOrWhiteSpace(r.Value) || r.Value.Length > 500) return Bad("Valor inválido.");
                if (string.IsNullOrWhiteSpace(r.Source) || r.Source.Trim().Length < 3 || r.Source.Length > 500)
                    return Bad("Todo parámetro requiere su fuente (norma, resolución o decisión interna).");
                await using var tx = await c.BeginTransactionAsync(ctx.RequestAborted);
                if (!await SettingsStore.InsertParameterAsync(c, tx, r, IdentityEndpoints.UserIdOf(ctx.User), ctx.RequestAborted))
                    return IdentityEndpoints.Problem(409, "Ya existe un valor con esa vigencia. Los parámetros no se modifican: registre una vigencia nueva.");
                await AuditLog.WriteAsync(c, tx, Actor.From(ctx), "parameter.add", "parameter", r.Key, new { validFrom = r.ValidFrom, r.Value, r.Source }, ctx.RequestAborted);
                await tx.CommitAsync(ctx.RequestAborted);
                return Results.Created($"/api/parameters?key={r.Key}", new ParameterDto(r.Key!, r.ValidFrom, r.Value.Trim(), r.Source.Trim()));
            })).RequireAuthorization(Manage);
    }

    private static string? ValidateCurrency(SaveCurrencyRequest r)
    {
        if (!CurrencyCode().IsMatch(r.Code ?? "")) return "El código de moneda debe ser ISO 4217 (3 letras mayúsculas).";
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 100) return "Nombre de moneda inválido.";
        if (string.IsNullOrWhiteSpace(r.Symbol) || r.Symbol.Length > 8) return "Símbolo de moneda inválido.";
        if (r.Decimals is < 0 or > 6) return "Los decimales deben estar entre 0 y 6.";
        return null;
    }
}
