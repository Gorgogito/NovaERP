using System.Globalization;
using Npgsql;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Treasury.Contracts;

namespace NovaERP.Modules.Treasury;

internal static partial class Endpoints
{
    /// <summary>
    /// Reglas de retención y percepción del IGV (docs/adr/0018-retenciones-percepciones.md). El sistema no sabe si la operación está
    /// exonerada ni si el proveedor está excluido de la retención: eso lo decide quien registra el pago.
    /// </summary>
    private static async Task<string?> CheckIgvRegimesAsync(NpgsqlConnection c, NpgsqlTransaction tx, IParameters pars, IReadOnlyList<PaymentLineInput> lines, string kind, DateOnly date, CancellationToken ct)
    {
        async Task<decimal> Number(string key, decimal fallback) =>
            await pars.GetAsync(c, key, date, ct) is { } p && decimal.TryParse(p.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : fallback;
        var rate = await Number(TreasuryParameters.RetentionRate, TreasuryParameters.DefaultRetentionRate);
        var threshold = await Number(TreasuryParameters.RetentionThreshold, TreasuryParameters.DefaultRetentionThreshold);
        var agent = string.Equals((await pars.GetAsync(c, TreasuryParameters.RetentionAgent, date, ct))?.Value, "true", StringComparison.OrdinalIgnoreCase);

        var documents = new Dictionary<Guid, (string DocType, string Number, decimal Amount, bool Detraction, bool Withholding)>();   // Amount incluye las notas
        await using (var q = new NpgsqlCommand("""
            select i.id, i.doc_type, i.number, b.amount + b.adjusted, i.detraction_amount > 0, i.withholding_rate > 0
            from treasury.open_items i join treasury.balances b on b.id = i.id where i.id = any(@ids)
            """, c, tx))
        {
            q.Parameters.AddWithValue("ids", lines.Select(l => l.OpenItemId).ToArray());
            await using var rd = await q.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct)) documents[rd.GetGuid(0)] = (rd.GetString(1), rd.GetString(2), rd.GetDecimal(3), rd.GetBoolean(4), rd.GetBoolean(5));
        }
        var payable = kind == OpenItemKinds.Payable;
        // No se retiene solo si el pago y la suma de los comprobantes involucrados (con sus notas) no superan el mínimo.
        var belowMinimum = lines.Sum(l => l.Amount) <= threshold && documents.Values.Sum(d => d.Amount) <= threshold;
        foreach (var l in lines.Where(l => l.Retention > 0 || l.Perception > 0))
        {
            var d = documents[l.OpenItemId];
            if (d.DocType != "01") return $"{d.Number}: la retención y la percepción del IGV solo se registran sobre facturas.";
            if (d.Detraction) return $"{d.Number} está sujeta a detracción: no lleva retención ni percepción.";
            if (d.Withholding) return $"{d.Number} ya tiene retención de renta.";
            if (l.Retention > 0)
            {
                if (payable && !agent) return $"La empresa no está registrada como agente de retención (parámetro {TreasuryParameters.RetentionAgent}).";
                if (belowMinimum) return $"{d.Number}: no se retiene cuando el pago y los comprobantes no superan {threshold.ToString("0.00", CultureInfo.InvariantCulture)}.";
                var expected = decimal.Round(l.Amount * rate, 2, MidpointRounding.AwayFromZero);
                if (Math.Abs(l.Retention - expected) > 0.05m) return $"{d.Number}: la retención del importe indicado es {expected.ToString("0.00", CultureInfo.InvariantCulture)}.";
                if (!payable && string.IsNullOrWhiteSpace(l.Certificate)) return $"{d.Number}: indique el número del comprobante de retención del cliente.";
            }
            if (l.Perception > 0)
            {
                // La tasa depende del bien y del cliente (0.5 %, 1 %, 2 %): solo se descarta lo que no puede ser una percepción.
                if (l.Perception > decimal.Round(l.Amount * 0.1m, 2)) return $"{d.Number}: la percepción no puede superar el 10 % del importe.";
                if (payable && string.IsNullOrWhiteSpace(l.Certificate)) return $"{d.Number}: indique el número del comprobante de percepción del proveedor.";
            }
        }
        return null;
    }
}
