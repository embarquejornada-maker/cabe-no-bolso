using Microsoft.AspNetCore.Identity;

namespace CabeNoBolso;

public sealed class PasswordService
{
    public const int MinLength = 8;
    public const int MaxLength = 128;

    private readonly PasswordHasher<string> _hasher = new();
    private readonly string _dummyHash;

    public PasswordService()
    {
        _dummyHash = _hasher.HashPassword("dummy", "senha-reserva-apenas-para-tempo");
    }

    public string Hash(string email, string password)
        => _hasher.HashPassword(email, password);

    public bool Verify(string email, string? hash, string password)
    {
        var result = _hasher.VerifyHashedPassword(email, hash ?? _dummyHash, password);
        return hash is not null && result != PasswordVerificationResult.Failed;
    }

    public static string? Validate(string? password, string? confirmation)
    {
        if (string.IsNullOrEmpty(password))
            return Mensagens.SenhaCurta;
        if (password.Length < MinLength)
            return Mensagens.SenhaCurta;
        if (password.Length > MaxLength)
            return Mensagens.SenhaLonga;
        if (!string.Equals(password, confirmation, StringComparison.Ordinal))
            return Mensagens.SenhasDiferentes;
        return null;
    }
}
