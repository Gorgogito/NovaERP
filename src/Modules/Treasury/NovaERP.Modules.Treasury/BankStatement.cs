using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Treasury;

internal static partial class Endpoints
{
    private const int MaxStatementChars = 1_000_000;
    private const int MatchWindowDays = 5;

    private static void MapStatement(RouteGroupBuilder g)
    {
        g.MapGet("/accounts/{id:guid}/statement", (Guid id, HttpContext ctx, ITenantDatabase db) =>
            db.RunAsync(ctx, async c => Results.Ok(await StatementAsync(c, id, ctx.RequestAborted)))).RequireAuthorization(TreasuryPermissions.Read);
        g.MapPost("/accounts/{id:guid}/statement", (Guid id, ImportStatementRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, c => ImportStatementAsync(id, r, ctx, c, audit))).RequireAuthorization(TreasuryPermissions.Reconcile);
        g.MapPost("/statement-lines/{id:guid}/match", (Guid id, MatchLineRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, c => ChangeLineAsync(id, ctx, c, audit, "treasury.statement_match", async (tx, line) =>
            {
                if (line.PaymentId is not null || line.Dismissed) return "La línea ya está casada o descartada.";
                return await MatchAsync(c, tx, id, line.AccountId, line.Date, line.Amount, r.PaymentId, ctx.RequestAborted)
                    ? null : "El movimiento no corresponde: debe ser de la misma cuenta, del mismo importe y sentido, y no estar conciliado ni revertido.";
            }))).RequireAuthorization(TreasuryPermissions.Reconcile);
        g.MapPost("/statement-lines/{id:guid}/unmatch", (Guid id, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, c => ChangeLineAsync(id, ctx, c, audit, "treasury.statement_unmatch", async (tx, line) =>
            {
                if (line.PaymentId is { } payment)
                    await ExecuteAsync(c, tx, "update treasury.payments set reconciled_on = null where id = @id", ctx.RequestAborted, ("id", payment));
                await ExecuteAsync(c, tx, "update treasury.statement_lines set payment_id = null, dismissed_reason = null where id = @id", ctx.RequestAborted, ("id", id));
                return null;
            }))).RequireAuthorization(TreasuryPermissions.Reconcile);
        g.MapPost("/statement-lines/{id:guid}/dismiss", (Guid id, DismissLineRequest r, HttpContext ctx, ITenantDatabase db, IAuditWriter audit) =>
            db.RunAsync(ctx, c => ChangeLineAsync(id, ctx, c, audit, "treasury.statement_dismiss", async (tx, line) =>
            {
                var reason = r.Reason?.Trim() ?? "";
                if (reason.Length is < 3 or > 200) return "Indique el motivo (3 a 200 caracteres).";
                if (line.PaymentId is not null) return "La línea está casada: desvincúlela primero.";
                await ExecuteAsync(c, tx, "update treasury.statement_lines set dismissed_reason = @r where id = @id", ctx.RequestAborted, ("id", id), ("r", reason));
                return null;
            }))).RequireAuthorization(TreasuryPermissions.Reconcile);
    }

    private sealed record LineState(Guid AccountId, DateOnly Date, decimal Amount, Guid? PaymentId, bool Dismissed);

    private static async Task ExecuteAsync(NpgsqlConnection c, NpgsqlTransaction tx, string sql, CancellationToken ct, params (string Name, object Value)[] values)
    {
        await using var q = new NpgsqlCommand(sql, c, tx);
        foreach (var (name, value) in values) q.Parameters.AddWithValue(name, value);
        await q.ExecuteNonQueryAsync(ct);
    }

    private static async Task<IResult> ChangeLineAsync(Guid id, HttpContext ctx, NpgsqlConnection c, IAuditWriter audit, string action,
        Func<NpgsqlTransaction, LineState, Task<string?>> change)
    {
        var ct = ctx.RequestAborted;
        await using var tx = await c.BeginTransactionAsync(ct);
        LineState line;
        await using (var q = new NpgsqlCommand("select account_id, date, amount, payment_id, dismissed_reason is not null from treasury.statement_lines where id = @id for update", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return Results.NotFound();
            line = new(r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetDecimal(2), r.IsDBNull(3) ? null : r.GetGuid(3), r.GetBoolean(4));
        }
        if (await change(tx, line) is { } problem) return Problem(409, problem);
        await audit.WriteAsync(c, tx, ctx, action, "treasury_statement_line", id.ToString(), new { line.Date, line.Amount }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await StatementAsync(c, line.AccountId, ct));
    }

    /// <summary>Casa una línea con un movimiento y lo concilia con la fecha del banco. False si no son compatibles.</summary>
    private static async Task<bool> MatchAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid lineId, Guid accountId, DateOnly date, decimal amount, Guid paymentId, CancellationToken ct)
    {
        await using (var up = new NpgsqlCommand("""
            update treasury.payments set reconciled_on = @d
            where id = @p and account_id = @a and reversed_at is null and reconciled_on is null and amount = @am and flow = @f
            """, c, tx))
        {
            up.Parameters.AddWithValue("p", paymentId); up.Parameters.AddWithValue("a", accountId); up.Parameters.AddWithValue("d", date);
            up.Parameters.AddWithValue("am", Math.Abs(amount)); up.Parameters.AddWithValue("f", amount > 0 ? "in" : "out");
            if (await up.ExecuteNonQueryAsync(ct) == 0) return false;
        }
        await ExecuteAsync(c, tx, "update treasury.statement_lines set payment_id = @p where id = @id", ct, ("id", lineId), ("p", paymentId));
        return true;
    }

    private static async Task<IResult> ImportStatementAsync(Guid accountId, ImportStatementRequest r, HttpContext ctx, NpgsqlConnection c, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        if (string.IsNullOrWhiteSpace(r.Content) || r.Content.Length > MaxStatementChars) return Problem(400, "El extracto está vacío o supera 1 MB.");
        var (rows, error) = StatementParser.Parse(r.Content);
        if (error is not null) return Problem(400, error);

        await using var tx = await c.BeginTransactionAsync(ct);
        // El bloqueo de la cuenta evita que dos importaciones simultáneas dupliquen líneas.
        await using (var q = new NpgsqlCommand("select 1 from treasury.accounts where id = @id for update", c, tx))
        {
            q.Parameters.AddWithValue("id", accountId);
            if (await q.ExecuteScalarAsync(ct) is null) return Results.NotFound();
        }

        // Volver a cargar un extracto que se solapa no duplica: de cada línea igual solo entran las que excedan las ya guardadas.
        var imported = 0;
        var position = 0;
        foreach (var group in rows.GroupBy(x => x))
        {
            var row = group.Key;
            long existing;
            await using (var q = new NpgsqlCommand("""
                select count(*) from treasury.statement_lines
                where account_id = @a and date = @d and amount = @am and description = @t and reference is not distinct from @ref
                """, c, tx))
            {
                q.Parameters.AddWithValue("a", accountId); q.Parameters.AddWithValue("d", row.Date); q.Parameters.AddWithValue("am", row.Amount);
                q.Parameters.AddWithValue("t", row.Description); q.Parameters.Add(new NpgsqlParameter("ref", NpgsqlTypes.NpgsqlDbType.Text) { Value = (object?)row.Reference ?? DBNull.Value });
                existing = (long)(await q.ExecuteScalarAsync(ct))!;
            }
            for (var i = existing; i < group.Count(); i++)
            {
                await ExecuteAsync(c, tx, """
                    insert into treasury.statement_lines(id, account_id, date, description, reference, amount, imported_by, position)
                    values (@id, @a, @d, @t, @ref, @am, @by, @pos)
                    """, ct, ("id", Guid.NewGuid()), ("a", accountId), ("d", row.Date), ("t", row.Description), ("ref", (object?)row.Reference ?? DBNull.Value),
                    ("am", row.Amount), ("by", (object?)CurrentUser.Id(ctx) ?? DBNull.Value), ("pos", position++));
                imported++;
            }
        }

        var matched = await AutoMatchAsync(c, tx, accountId, ct);
        await audit.WriteAsync(c, tx, ctx, "treasury.statement_import", "treasury_account", accountId.ToString(), new { imported, matched }, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new StatementImportResult(imported, rows.Count - imported, matched));
    }

    /// <summary>
    /// Casa solo lo que no admite duda: una línea con un único movimiento posible (mismo importe y sentido, a pocos días) que
    /// ninguna otra línea reclama. Si coincide el número de operación, ese criterio decide primero.
    /// </summary>
    private static async Task<int> AutoMatchAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid accountId, CancellationToken ct)
    {
        var candidates = new List<(Guid Line, DateOnly Date, decimal Amount, Guid Payment, bool SameReference)>();
        await using (var q = new NpgsqlCommand("""
            select l.id, l.date, l.amount, p.id, coalesce(lower(trim(l.reference)) = lower(trim(p.reference)), false)
            from treasury.statement_lines l
            join treasury.payments p on p.account_id = l.account_id and p.amount = abs(l.amount) and p.flow = case when l.amount > 0 then 'in' else 'out' end
                 and p.reversed_at is null and p.reconciled_on is null and abs(p.date - l.date) <= @days
            where l.account_id = @a and l.payment_id is null and l.dismissed_reason is null
            """, c, tx))
        {
            q.Parameters.AddWithValue("a", accountId); q.Parameters.AddWithValue("days", MatchWindowDays);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) candidates.Add((r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetDecimal(2), r.GetGuid(3), r.GetBoolean(4)));
        }
        var matched = 0;
        foreach (var byReference in new[] { true, false })
        {
            var open = candidates.Where(x => !byReference || x.SameReference).ToList();
            var unique = open.Where(x => open.Count(o => o.Line == x.Line) == 1 && open.Count(o => o.Payment == x.Payment) == 1).ToList();
            foreach (var m in unique)
            {
                if (!await MatchAsync(c, tx, m.Line, accountId, m.Date, m.Amount, m.Payment, ct)) continue;
                matched++;
                candidates.RemoveAll(o => o.Line == m.Line || o.Payment == m.Payment);
            }
        }
        return matched;
    }

    private static async Task<StatementView> StatementAsync(NpgsqlConnection c, Guid accountId, CancellationToken ct)
    {
        var lines = new List<StatementLineDto>();
        await using (var q = new NpgsqlCommand("""
            select l.id, l.date, l.description, l.reference, l.amount, l.payment_id, p.number, l.dismissed_reason
            from treasury.statement_lines l left join treasury.payments p on p.id = l.payment_id
            where l.account_id = @a order by l.date desc, l.imported_at desc, l.position limit 500
            """, c))
        {
            q.Parameters.AddWithValue("a", accountId);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                lines.Add(new(r.GetGuid(0), r.GetFieldValue<DateOnly>(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetDecimal(4),
                    r.IsDBNull(5) ? null : r.GetGuid(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7)));
        }
        var unmatched = new List<UnmatchedPayment>();
        await using (var q = new NpgsqlCommand("""
            select id, number, date, partner_name, reference, case when flow = 'in' then amount else -amount end
            from treasury.payments where account_id = @a and reversed_at is null and reconciled_on is null order by date desc, number desc limit 500
            """, c))
        {
            q.Parameters.AddWithValue("a", accountId);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                unmatched.Add(new(r.GetGuid(0), r.GetString(1), r.GetFieldValue<DateOnly>(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetDecimal(5)));
        }
        return new(lines, unmatched);
    }
}

/// <summary>
/// Lee el extracto en CSV. La primera fila nombra las columnas: fecha, descripción, referencia (opcional) e importe con signo, o
/// cargo y abono por separado. Se ignoran las filas sin fecha (títulos y saldos).
/// </summary>
internal static partial class StatementParser
{
    internal sealed record Row(DateOnly Date, string Description, string? Reference, decimal Amount);

    [GeneratedRegex(@"^-?\d{1,3}(\.\d{3})*,\d{1,2}$|^-?\d+,\d{1,2}$")] private static partial Regex CommaDecimal();

    private static string Key(string header) => new string(header.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .Where(ch => char.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark && (char.IsLetterOrDigit(ch) || ch == ' ')).ToArray()).Trim();

    public static (List<Row> Rows, string? Error) Parse(string content)
    {
        var lines = content.TrimStart('﻿').Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var header = lines.FindIndex(l => Key(l).StartsWith("fecha", StringComparison.Ordinal));
        if (header < 0) return ([], "No se encontró la fila de encabezados: debe empezar por «Fecha».");
        var delimiter = new[] { ';', '\t', '|', ',' }.OrderByDescending(d => lines[header].Count(ch => ch == d)).First();
        var columns = Split(lines[header], delimiter).Select(Key).ToList();
        int Find(params string[] names) => columns.FindIndex(col => names.Any(n => col == n || col.StartsWith(n + " ", StringComparison.Ordinal)));

        int date = Find("fecha"), text = Find("descripcion", "glosa", "concepto", "detalle"), reference = Find("referencia", "operacion", "numero", "nro", "n"),
            amount = Find("importe", "monto"), debit = Find("cargo", "cargos", "debito", "retiro"), credit = Find("abono", "abonos", "credito", "deposito");
        if (text < 0) return ([], "Falta la columna de descripción (descripción, glosa o concepto).");
        if (amount < 0 && (debit < 0 || credit < 0)) return ([], "Falta la columna «Importe», o las columnas «Cargo» y «Abono».");

        var rows = new List<Row>();
        for (var i = header + 1; i < lines.Count; i++)
        {
            var fields = Split(lines[i], delimiter);
            string Field(int index) => index >= 0 && index < fields.Count ? fields[index].Trim() : "";
            if (!DateOnly.TryParseExact(Field(date), ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
            decimal? value;
            if (amount >= 0) value = Number(Field(amount));
            else
            {
                var outflow = Field(debit).Length == 0 ? 0m : Number(Field(debit));
                var inflow = Field(credit).Length == 0 ? 0m : Number(Field(credit));
                value = outflow is null || inflow is null ? null : Math.Abs(inflow.Value) - Math.Abs(outflow.Value);
            }
            if (value is null) return ([], $"Línea {i + 1}: el importe no es un número.");
            if (value == 0) continue;
            var description = Field(text);
            var operation = Field(reference);
            rows.Add(new(day, description.Length > 200 ? description[..200] : description,
                operation.Length == 0 ? null : operation.Length > 60 ? operation[..60] : operation, value.Value));
        }
        return rows.Count == 0 ? ([], "No se encontraron movimientos: las fechas deben ser dd/mm/aaaa.") : (rows, null);
    }

    private static decimal? Number(string raw)
    {
        var s = raw.Replace("S/", "", StringComparison.OrdinalIgnoreCase).Replace(" ", "").Replace(" ", "");
        var negative = s.Length > 1 && s[0] == '(' && s[^1] == ')';
        if (negative) s = s[1..^1];
        else if (s.EndsWith('-')) { negative = true; s = s[..^1]; }
        s = CommaDecimal().IsMatch(s) ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        return decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && Math.Abs(v) < 1_000_000_000_000m
            ? decimal.Round(negative ? -v : v, 2) : null;
    }

    private static List<string> Split(string line, char delimiter)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (ch == delimiter && !quoted) { fields.Add(current.ToString()); current.Clear(); }
            else current.Append(ch);
        }
        fields.Add(current.ToString());
        return fields;
    }
}
