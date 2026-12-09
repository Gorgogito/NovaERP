using System.Data.Common;

namespace NovaERP.Modules.Platform.Contracts;

public sealed record IssuedNumber(string SeriesCode, long Number, string Formatted);

/// <summary>
/// Emite el siguiente número de una serie. DEBE llamarse con la conexión y la transacción del documento:
/// el número y el documento se confirman o se revierten juntos (numeración sin saltos), y la fila de la
/// serie queda bloqueada hasta el final de la transacción, lo que serializa a los emisores concurrentes.
/// </summary>
public interface INumberSeries
{
    Task<IssuedNumber> NextAsync(DbConnection connection, DbTransaction transaction, string documentType, string seriesCode, CancellationToken ct = default);
}
