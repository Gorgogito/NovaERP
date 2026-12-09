using Microsoft.AspNetCore.Identity;

namespace NovaERP.Modules.Platform.Identity;

/// <summary>Hash (PBKDF2 con sal, del framework) y política mínima de contraseñas.</summary>
internal sealed class PasswordService
{
    public const int MinLength = 12;
    private readonly PasswordHasher<object> _hasher = new();
    private static readonly object Subject = new();

    public string Hash(string password) => _hasher.HashPassword(Subject, password);

    public bool Verify(string hash, string password)
        => _hasher.VerifyHashedPassword(Subject, hash, password) is PasswordVerificationResult.Success
                                                                  or PasswordVerificationResult.SuccessRehashNeeded;

    /// <summary>Hash falso para igualar el tiempo de respuesta cuando el usuario no existe.</summary>
    public string DummyHash { get; } = new PasswordHasher<object>().HashPassword(new object(), Guid.NewGuid().ToString("N"));

    public static string? Validate(string? password, string? username = null)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            return $"La contraseña debe tener al menos {MinLength} caracteres.";
        if (password.Length > 200) return "La contraseña es demasiado larga.";
        if (username is not null && password.Contains(username, StringComparison.OrdinalIgnoreCase))
            return "La contraseña no puede contener el nombre de usuario.";
        if (password.Distinct().Count() < 5) return "La contraseña es demasiado simple.";
        return null;
    }
}
