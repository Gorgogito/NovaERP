using System.Text.RegularExpressions;
using NovaERP.Modules.MasterData.Contracts;

namespace NovaERP.Modules.MasterData;

/// <summary>Reglas puras de validación de socios y artículos.</summary>
internal static partial class Rules
{
    [GeneratedRegex("^[A-Z]{3}$")] private static partial Regex Currency();
    [GeneratedRegex("^[A-Z0-9][A-Z0-9._-]{0,29}$")] private static partial Regex ItemCode();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex Email();

    public static bool IsEmail(string? e) => e is null || (e.Length <= 200 && Email().IsMatch(e));

    public static string? Partner(SavePartnerRequest r)
    {
        if (!r.IsCustomer && !r.IsSupplier) return "El socio debe ser cliente, proveedor o ambos.";
        if (string.IsNullOrWhiteSpace(r.LegalName) || r.LegalName.Length > 250) return "Razón social o nombre inválido.";
        if (r.TradeName is { Length: > 250 } || r.Address is { Length: > 300 } || r.Phone is { Length: > 40 }) return "Algún dato supera la longitud permitida.";
        if (PeruDocuments.Validate(r.DocType, r.DocNumber) is { } doc) return doc;
        if (!IsEmail(r.Email)) return "Correo inválido.";
        if (r.PaymentTermsDays is < 0 or > 365) return "Los días de crédito deben estar entre 0 y 365.";
        if (r.CreditLimit < 0 || decimal.Round(r.CreditLimit, 2) != r.CreditLimit) return "Límite de crédito inválido (no negativo, 2 decimales).";
        if (r.CurrencyCode is not null && !Currency().IsMatch(r.CurrencyCode)) return "Moneda inválida.";
        return null;
    }

    public static string? Contact(SaveContactRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 200) return "Nombre de contacto inválido.";
        if (!IsEmail(r.Email)) return "Correo inválido.";
        if (r.Role is { Length: > 100 } || r.Phone is { Length: > 40 }) return "Algún dato supera la longitud permitida.";
        return null;
    }

    public static string? Item(SaveItemRequest r)
    {
        if (!ItemCode().IsMatch(r.Code ?? "")) return "Código de artículo inválido (A-Z, 0-9, punto, guion; hasta 30).";
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 250) return "Nombre inválido.";
        if (r.ExistenceType is not (null or "01" or "02" or "03" or "04" or "05" or "99")) return "Tipo de existencia: 01, 02, 03, 04, 05 o 99 (tabla 5).";
        if (!ItemKinds.All.Contains(r.Kind)) return $"Tipo inválido. Use: {string.Join(", ", ItemKinds.All)}.";
        if (!TaxAffectations.All.Contains(r.TaxAffectation)) return $"Afectación inválida. Use: {string.Join(", ", TaxAffectations.All)}.";
        if (!r.IsSold && !r.IsPurchased) return "El artículo debe poder venderse o comprarse.";
        if (r.ListPrice < 0 || decimal.Round(r.ListPrice, 4) != r.ListPrice) return "Precio inválido (no negativo, hasta 4 decimales).";
        if (r.CurrencyCode is not null && !Currency().IsMatch(r.CurrencyCode)) return "Moneda inválida.";
        return null;
    }
}
