using System.Globalization;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace NovaERP.BuildingBlocks.Persistence;

/// <summary>
/// Búsqueda, orden y paginación de una lista, leídos de <c>q</c>, <c>sort</c>, <c>dir</c>, <c>page</c> y <c>take</c>.
/// La respuesta sigue siendo un arreglo; el total de coincidencias viaja en la cabecera <c>X-Total-Count</c>.
/// </summary>
public sealed record ListPage(string? Q, string? Sort, bool Descending, int Page, int Take)
{
    public const string TotalHeader = "X-Total-Count";
    private const int MaxTake = 200, DefaultTake = 50, MaxSearch = 100;

    public static ListPage From(HttpRequest request)
    {
        var query = request.Query;
        var q = query["q"].ToString().Trim();
        if (q.Length > MaxSearch) q = q[..MaxSearch];
        return new(q.Length == 0 ? null : q, query["sort"].ToString(), query["dir"] == "desc",
            Math.Clamp(Number(query["page"], 1), 1, 1_000_000), Math.Clamp(Number(query["take"], DefaultTake), 1, MaxTake));

        static int Number(string? text, int fallback) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;
    }

    private string? Pattern => Q is null ? null : "%" + Q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    /// <summary>
    /// Ejecuta la consulta paginada y anota el total en la respuesta.
    /// Los fragmentos SQL son constantes del código: del cliente solo llegan valores como parámetros
    /// y la clave de orden, que se usa únicamente para elegir dentro de <paramref name="sortable"/>.
    /// </summary>
    /// <param name="select">Columnas, sin la palabra select.</param>
    /// <param name="from">Tablas y condiciones fijas, desde <c>from</c>; debe terminar dentro de un <c>where</c>.</param>
    /// <param name="search">Expresiones de texto en las que se busca <c>q</c>.</param>
    /// <param name="order">Orden cuando no se pide ninguno.</param>
    /// <param name="unique">Columna que desempata, para que las páginas no repitan ni salten filas.</param>
    public async Task<List<T>> ReadAsync<T>(NpgsqlConnection c, HttpResponse response, string select, string from, string[] search,
        IReadOnlyDictionary<string, string> sortable, string order, string unique, Action<NpgsqlParameterCollection>? bind,
        Func<NpgsqlDataReader, T> map, CancellationToken ct)
    {
        var where = $"{from} and (@q::text is null or {string.Join(" or ", search.Select(x => $"{x} ilike @q::text"))})";
        void Bind(NpgsqlParameterCollection p)
        {
            p.AddWithValue("q", (object?)Pattern ?? DBNull.Value);
            bind?.Invoke(p);
        }

        await using (var count = new NpgsqlCommand($"select count(*) {where}", c))
        {
            Bind(count.Parameters);
            response.Headers[TotalHeader] = ((long)(await count.ExecuteScalarAsync(ct))!).ToString(CultureInfo.InvariantCulture);
        }

        var by = Sort is not null && sortable.TryGetValue(Sort, out var column) ? $"{column} {(Descending ? "desc" : "asc")}" : order;
        await using var cmd = new NpgsqlCommand($"select {select} {where} order by {by}, {unique} limit @take offset @skip", c);
        Bind(cmd.Parameters);
        cmd.Parameters.AddWithValue("take", Take);
        cmd.Parameters.AddWithValue("skip", (long)(Page - 1) * Take);
        var rows = new List<T>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) rows.Add(map(r));
        return rows;
    }
}
