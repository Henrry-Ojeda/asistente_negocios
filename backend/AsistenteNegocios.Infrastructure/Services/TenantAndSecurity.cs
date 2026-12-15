using System.Security.Cryptography;
using AsistenteNegocios.Core.Interfaces;

namespace AsistenteNegocios.Infrastructure.Services;

public class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }
    public bool IsSuperAdmin { get; private set; }

    public void SetTenant(Guid? tenantId, bool isSuperAdmin = false)
    {
        TenantId = tenantId;
        IsSuperAdmin = isSuperAdmin;
    }
}

public static class PasswordHasher
{
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 100_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public static bool Verify(string password, string storedHash)
    {
        var parts = storedHash.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2") return false;
        if (!int.TryParse(parts[1], out var iterations)) return false;
        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

/// <summary>Cifrado autenticado AES-256-GCM para secretos por empresa (ej. Gemini API Key).</summary>
public class SecretProtector
{
    private readonly byte[] _key;

    public SecretProtector(string masterSecret)
    {
        var material = string.IsNullOrWhiteSpace(masterSecret)
            ? "AsistenteNegocios_Default_Master_Key_ChangeMe_2026"
            : masterSecret;
        _key = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(material));
    }

    public string Encrypt(string plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext)) return string.Empty;
        var plainBytes = System.Text.Encoding.UTF8.GetBytes(plaintext.Trim());
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, plainBytes, cipher, tag);
        return $"v1:{Convert.ToBase64String(nonce)}:{Convert.ToBase64String(tag)}:{Convert.ToBase64String(cipher)}";
    }

    public string Decrypt(string encrypted)
    {
        if (string.IsNullOrWhiteSpace(encrypted)) return string.Empty;
        var parts = encrypted.Split(':');
        if (parts.Length != 4 || parts[0] != "v1") return string.Empty;
        try
        {
            var nonce = Convert.FromBase64String(parts[1]);
            var tag = Convert.FromBase64String(parts[2]);
            var cipher = Convert.FromBase64String(parts[3]);
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(_key, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return System.Text.Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string MaskKey(string rawKey)
    {
        var k = (rawKey ?? "").Trim();
        if (k.Length <= 8) return k.Length == 0 ? "" : "••••";
        return $"{k[..4]}••••{k[^4..]}";
    }

    public static string GenerateWebhookSecret() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
}
