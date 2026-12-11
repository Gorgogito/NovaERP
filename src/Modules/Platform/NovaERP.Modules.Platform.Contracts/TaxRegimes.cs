using System.Data.Common;

namespace NovaERP.Modules.Platform.Contracts;

/// <summary>Padrones de SUNAT que afectan a la retención y a la percepción del IGV.</summary>
public static class TaxRegistryKinds
{
    public const string RetentionAgent = "retention_agent", PerceptionAgent = "perception_agent", GoodTaxpayer = "good_taxpayer", PerceptionExempt = "perception_exempt";
    public static readonly IReadOnlyList<string> All = [RetentionAgent, PerceptionAgent, GoodTaxpayer, PerceptionExempt];
}

/// <summary>Parámetros "true" si SUNAT designó a la empresa agente de retención o de percepción.</summary>
public static class TaxAgentParameters
{
    public const string RetentionAgent = "tax.retention_agent", PerceptionAgent = "tax.perception_agent";

    public static async Task<bool> IsAsync(this IParameters parameters, DbConnection c, string key, DateOnly date, CancellationToken ct = default) =>
        string.Equals((await parameters.GetAsync(c, key, date, ct))?.Value, "true", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Régimen de percepción (catálogo 22), su código de cargo en el comprobante (catálogo 53) y su tasa.</summary>
public sealed record PerceptionRegime(string Code, string ChargeCode, decimal Rate, string Name);

public static class PerceptionRegimes
{
    public static readonly IReadOnlyList<PerceptionRegime> All =
    [
        new("01", "51", 0.02m, "Venta interna"),
        new("02", "52", 0.01m, "Adquisición de combustible"),
        new("03", "53", 0.005m, "Agente de percepción con tasa especial"),
    ];

    public static PerceptionRegime? Find(string? code) => All.FirstOrDefault(r => r.Code == code);
}

public interface ITaxRegistry
{
    /// <summary>Padrones en los que figura el RUC a la fecha.</summary>
    Task<IReadOnlySet<string>> KindsAsync(DbConnection connection, string? ruc, DateOnly date, CancellationToken ct = default);
}
