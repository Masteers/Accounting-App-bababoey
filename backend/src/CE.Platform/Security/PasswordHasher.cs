using System.Security.Cryptography;

namespace CE.Platform.Security;

/// <summary>PBKDF2-SHA256. Format: pbkdf2-sha256$iterații$salt(base64)$hash(base64).</summary>
public static class PasswordHasher
{
    private const int Iterations = 210_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;
    public const int MinLength = 6;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], out var it)) return false;
        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, it, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public static IReadOnlyList<string> ValidateNew(string password, string confirmation)
    {
        var errors = new List<string>();
        if (password.Length < MinLength) errors.Add($"Parola trebuie să aibă cel puțin {MinLength} caractere.");
        if (password != confirmation) errors.Add("Parola și confirmarea nu coincid.");
        return errors;
    }
}
