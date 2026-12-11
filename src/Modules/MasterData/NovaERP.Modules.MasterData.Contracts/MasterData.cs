using System.Data.Common;
using System.Text.Json;

namespace NovaERP.Modules.MasterData.Contracts;

public static class MasterDataPermissions
{
    public const string PartnersRead = "masterdata.partners.read";
    public const string PartnersManage = "masterdata.partners.manage";
    public const string ItemsRead = "masterdata.items.read";
    public const string ItemsManage = "masterdata.items.manage";
    public static readonly IReadOnlyList<string> All = [PartnersRead, PartnersManage, ItemsRead, ItemsManage];
}

/// <summary>Tipos de documento de identidad (catálogo 06 de SUNAT, los de uso común). Verificar contra el catálogo vigente al integrar la facturación electrónica.</summary>
public static class DocTypes
{
    public const string None = "0", Dni = "1", ForeignerCard = "4", Ruc = "6", Passport = "7", DiplomaticId = "A";
    public static readonly IReadOnlyList<string> All = [None, Dni, ForeignerCard, Ruc, Passport, DiplomaticId];
}

/// <summary>Validación de documentos de identidad peruanos (pura, sin base de datos).</summary>
public static class PeruDocuments
{
    private static readonly int[] RucWeights = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];
    private static readonly string[] RucPrefixes = ["10", "15", "16", "17", "20"];   // 10 persona natural, 20 persona jurídica; 16 no confirmado en la referencia

    public static bool IsDigits(string s, int length) => s.Length == length && s.All(char.IsAsciiDigit);

    /// <summary>RUC: 11 dígitos, prefijo conocido y dígito verificador (módulo 11).</summary>
    public static bool IsValidRuc(string? ruc)
    {
        if (ruc is null || !IsDigits(ruc, 11) || !RucPrefixes.Contains(ruc[..2])) return false;
        var sum = 0;
        for (var i = 0; i < 10; i++) sum += (ruc[i] - '0') * RucWeights[i];
        return ruc[10] - '0' == (11 - sum % 11) % 10;
    }

    /// <summary>DNI: 8 dígitos (el dígito verificador no forma parte del número usado en comprobantes).</summary>
    public static bool IsValidDni(string? dni) => dni is not null && IsDigits(dni, 8);

    /// <summary>Devuelve el mensaje de error o null si es válido.</summary>
    public static string? Validate(string? docType, string? number)
    {
        number = number?.Trim();
        switch (docType)
        {
            case DocTypes.None: return string.IsNullOrEmpty(number) ? null : "Un socio sin documento no lleva número.";
            case DocTypes.Ruc: return IsValidRuc(number) ? null : "RUC inválido (11 dígitos con dígito verificador correcto).";
            case DocTypes.Dni: return IsValidDni(number) ? null : "DNI inválido (8 dígitos).";
            case DocTypes.ForeignerCard:
            case DocTypes.Passport:
            case DocTypes.DiplomaticId:
                return number is { Length: >= 5 and <= 15 } && number.All(char.IsAsciiLetterOrDigit) ? null : "Número de documento inválido (5 a 15 letras o dígitos).";
            default: return "Tipo de documento no soportado.";
        }
    }
}

// ---- Unidades de medida ----
public sealed record UomDto(string Code, string Name, bool IsActive);
public sealed record SaveUomRequest(string Code, string Name);

// ---- Socios de negocio ----
public sealed record ContactDto(Guid Id, string Name, string? Role, string? Email, string? Phone);
public sealed record SaveContactRequest(string Name, string? Role, string? Email, string? Phone);
public sealed record SavePartnerRequest(bool IsCustomer, bool IsSupplier, string DocType, string? DocNumber, string LegalName, string? TradeName,
    string? Email, string? Phone, string? Address, int PaymentTermsDays, decimal CreditLimit, string? CurrencyCode, bool IsActive,
    IReadOnlyDictionary<string, JsonElement>? Udf);
public sealed record PartnerDto(Guid Id, string Code, bool IsCustomer, bool IsSupplier, string DocType, string? DocNumber, string LegalName, string? TradeName,
    string? Email, string? Phone, string? Address, int PaymentTermsDays, decimal CreditLimit, string CurrencyCode, bool IsActive,
    JsonElement Udf, IReadOnlyList<ContactDto> Contacts);
public sealed record PartnerSummary(Guid Id, string Code, string DocType, string? DocNumber, string LegalName, bool IsCustomer, bool IsSupplier, bool IsActive);

// ---- Artículos ----
public static class ItemKinds
{
    public const string Inventory = "inventory", Service = "service", NonInventory = "non_inventory";
    public static readonly IReadOnlyList<string> All = [Inventory, Service, NonInventory];
}
public static class TaxAffectations
{
    public const string Taxed = "taxed", Exempt = "exempt", Unaffected = "unaffected";
    public static readonly IReadOnlyList<string> All = [Taxed, Exempt, Unaffected];
}
public sealed record SaveItemRequest(string Code, string Name, string Kind, string UomCode, bool IsSold, bool IsPurchased, string TaxAffectation,
    decimal ListPrice, string? CurrencyCode, bool IsActive, IReadOnlyDictionary<string, JsonElement>? Udf, string? ExistenceType = null);
public sealed record ItemDto(Guid Id, string Code, string Name, string Kind, string UomCode, bool IsSold, bool IsPurchased, string TaxAffectation,
    decimal ListPrice, string CurrencyCode, bool IsActive, JsonElement Udf, string ExistenceType = "01");

public sealed record PartnerInfo(Guid Id, string Name, string DocType, string? DocNumber, bool IsCustomer, bool IsSupplier, bool IsActive, int PaymentTermsDays);

/// <summary>Consulta mínima de socios para otros módulos (CRM, ventas…), sin exponer las tablas.</summary>
public interface IPartnerLookup
{
    /// <summary>Devuelve el nombre del socio activo, o null si no existe o está inactivo.</summary>
    Task<string?> ActiveNameAsync(DbConnection connection, Guid partnerId, CancellationToken ct = default);
    /// <summary>Datos del socio (activo o no), o null si no existe.</summary>
    Task<PartnerInfo?> GetAsync(DbConnection connection, Guid partnerId, CancellationToken ct = default);
}

public sealed record ItemInfo(Guid Id, string Code, string Name, string Kind, string UomCode, bool IsActive, bool IsSold, string TaxAffectation, decimal ListPrice, bool IsPurchased, string ExistenceType = "01");

/// <summary>Consulta de artículos para otros módulos (inventario, ventas, compras…).</summary>
public interface IItemLookup
{
    Task<IReadOnlyDictionary<Guid, ItemInfo>> FindAsync(DbConnection connection, IEnumerable<Guid> ids, CancellationToken ct = default);
}
