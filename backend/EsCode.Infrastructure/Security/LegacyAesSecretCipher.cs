using System.Security.Cryptography;
using System.Text;

namespace EsCode.Infrastructure.Security;

/// <summary>
/// Decrypt-only support for the old macOS/Linux format <c>aes:&lt;iv&gt;:&lt;cipher&gt;</c>, whose key was derived from
/// a constant in the source code. Nothing is encrypted this way any more; records in this format are re-encrypted
/// with the per-user master key the first time they are read.
/// </summary>
public static class LegacyAesSecretCipher
{
    public const string Prefix = "aes:";

    private static readonly byte[] EmbeddedKeyMaterial = Encoding.UTF8.GetBytes("EsCode.IDE.SecretEntropy.v1");

    public static bool IsLegacy(string? cipherText)
        => cipherText is not null && cipherText.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Returns the plaintext, or <c>null</c> when the record is malformed.</summary>
    public static string? TryDecrypt(string cipherText)
    {
        var parts = cipherText.Split(':');
        if (parts.Length != 3)
        {
            return null;
        }

        try
        {
            using var aes = Aes.Create();
            aes.Key = SHA256.HashData(EmbeddedKeyMaterial);
            aes.IV = Convert.FromBase64String(parts[1]);
            using var decryptor = aes.CreateDecryptor();
            var cipher = Convert.FromBase64String(parts[2]);
            return Encoding.UTF8.GetString(decryptor.TransformFinalBlock(cipher, 0, cipher.Length));
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }
}
