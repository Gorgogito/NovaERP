using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace NovaERP.Modules.Platform.Identity;

internal sealed record JwtOptions(byte[] Key, string Issuer, string Audience, TimeSpan AccessLifetime, TimeSpan RefreshLifetime, bool Enabled)
{
    public const int MinKeyBytes = 32;

    public static JwtOptions From(IConfiguration cfg)
    {
        var raw = cfg["Jwt:SigningKey"];
        var enabled = !string.IsNullOrEmpty(raw) && Encoding.UTF8.GetByteCount(raw) >= MinKeyBytes;
        // Sin clave válida la autenticación queda deshabilitada: se usa una clave efímera que ningún token puede satisfacer.
        var key = enabled ? Encoding.UTF8.GetBytes(raw!) : RandomNumberGenerator.GetBytes(MinKeyBytes);
        return new JwtOptions(key, cfg["Jwt:Issuer"] ?? "NovaERP", cfg["Jwt:Audience"] ?? "NovaERP",
            TimeSpan.FromMinutes(int.TryParse(cfg["Jwt:AccessMinutes"], out var m) ? m : 15),
            TimeSpan.FromDays(int.TryParse(cfg["Jwt:RefreshDays"], out var d) ? d : 7), enabled);
    }

    public TokenValidationParameters Validation() => new()
    {
        ValidateIssuer = true, ValidIssuer = Issuer,
        ValidateAudience = true, ValidAudience = Audience,
        ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Key),
        ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        NameClaimType = "name", RoleClaimType = "role",
    };
}

internal static class ClaimNames
{
    public const string Tenant = "tenant";
    public const string Permission = "perm";
}

internal sealed class TokenService(JwtOptions options)
{
    public bool Enabled => options.Enabled;
    public TimeSpan RefreshLifetime => options.RefreshLifetime;

    public (string Token, DateTimeOffset ExpiresAt) IssueAccessToken(Guid userId, string tenant, string username, string displayName, IEnumerable<string> permissions)
    {
        var now = DateTimeOffset.UtcNow;
        var expires = now + options.AccessLifetime;
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(ClaimNames.Tenant, tenant),
            new("preferred_username", username),
            new("name", displayName),
        };
        claims.AddRange(permissions.Distinct().Select(p => new Claim(ClaimNames.Permission, p)));

        var jwt = new JwtSecurityToken(options.Issuer, options.Audience, claims,
            notBefore: now.UtcDateTime, expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(options.Key), SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(jwt), expires);
    }

    public static string NewRefreshToken() => Base64Url(RandomNumberGenerator.GetBytes(32));
    public static string HashRefreshToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
