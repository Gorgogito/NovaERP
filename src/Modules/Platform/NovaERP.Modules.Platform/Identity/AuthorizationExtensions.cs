using Microsoft.AspNetCore.Authorization;

namespace NovaERP.Modules.Platform.Identity;

internal static class AuthorizationExtensions
{
    /// <summary>Crea una política por permiso: exige la claim "perm" con ese valor.</summary>
    public static AuthorizationBuilder AddPolicies(this AuthorizationBuilder builder, IEnumerable<string> permissions)
    {
        foreach (var p in permissions)
            builder.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim(ClaimNames.Permission, p));
        return builder;
    }
}
