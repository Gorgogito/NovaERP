using System.Security.Cryptography;
using System.Text;
using NovaERP.Modules.Approvals.Contracts;

namespace NovaERP.Modules.Approvals;

/// <summary>Reglas puras del motor de aprobaciones.</summary>
public static class Rules
{
    public static bool Matches(decimal? amountMin, decimal? amountMax, decimal? discountMin, IReadOnlyDictionary<string, decimal> facts)
    {
        if (amountMin is not null || amountMax is not null)
        {
            if (!facts.TryGetValue(ApprovalFacts.Amount, out var amount)) return false;
            if (amountMin is not null && amount < amountMin) return false;
            if (amountMax is not null && amount >= amountMax) return false;
        }
        if (discountMin is not null)
        {
            if (!facts.TryGetValue(ApprovalFacts.DiscountPct, out var d) || d < discountMin) return false;
        }
        return true;
    }

    /// <summary>'user:&lt;guid&gt;' o 'role:&lt;código&gt;'.</summary>
    public static bool TryParseApprover(string token, out string kind, out string value)
    {
        kind = value = "";
        var i = token?.IndexOf(':') ?? -1;
        if (i <= 0) return false;
        kind = token![..i]; value = token[(i + 1)..].Trim();
        return kind switch { "user" => Guid.TryParse(value, out _), "role" => value.Length is >= 1 and <= 50, _ => false };
    }

    public static bool IsEligible(IReadOnlyList<string> approvers, Guid userId, IReadOnlyCollection<string> roleCodes)
        => approvers.Any(a => TryParseApprover(a, out var k, out var v) && (k == "user" ? Guid.Parse(v) == userId : roleCodes.Contains(v.ToLowerInvariant())));

    public static string FactsHash(IReadOnlyDictionary<string, decimal> facts)
    {
        var canonical = string.Join(";", facts.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value.ToString("0.##########", System.Globalization.CultureInfo.InvariantCulture)}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public static string? ValidateTemplate(SaveTemplateRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.DocumentType) || r.DocumentType.Length > 50) return "Tipo de documento inválido.";
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 200) return "Nombre inválido.";
        if (r.AmountMin is null && r.AmountMax is null && r.DiscountMin is null) return "Defina al menos una condición (monto o descuento); una plantilla sin condiciones exigiría aprobar todo.";
        if (r.AmountMin is < 0 || r.AmountMax is < 0 || (r.AmountMin is not null && r.AmountMax is not null && r.AmountMax <= r.AmountMin)) return "Rango de montos inválido.";
        if (r.DiscountMin is < 0 or > 100) return "Descuento inválido (0 a 100).";
        if (r.Stages is null || r.Stages.Count == 0) return "Defina al menos una etapa.";
        var ordered = r.Stages.OrderBy(s => s.StageNo).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var s = ordered[i];
            if (s.StageNo != i + 1) return "Las etapas deben numerarse 1, 2, 3… sin saltos.";
            if (s.Approvers is null || s.Approvers.Count == 0) return $"La etapa {s.StageNo} requiere aprobadores.";
            if (s.Approvers.Any(a => !TryParseApprover(a, out _, out _))) return $"La etapa {s.StageNo} tiene un aprobador inválido (use user:<id> o role:<código>).";
            if (s.Approvers.Distinct().Count() != s.Approvers.Count) return $"La etapa {s.StageNo} repite aprobadores.";
            if (s.Required < 1) return $"La etapa {s.StageNo} requiere al menos 1 aprobación.";
            if (s.Approvers.All(a => a.StartsWith("user:")) && s.Required > s.Approvers.Count) return $"La etapa {s.StageNo} exige más aprobaciones que aprobadores.";
        }
        return null;
    }
}
