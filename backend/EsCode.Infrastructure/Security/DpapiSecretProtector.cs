using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using EsCode.Application.Interfaces;

namespace EsCode.Infrastructure.Security;

public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("EsCode.IDE.SecretEntropy.v1");

    public string Protect(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        var bytes = Encoding.UTF8.GetBytes(plainText);
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var encrypted = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
            return "dpapi:" + Convert.ToBase64String(encrypted);
        }

        // Cross-platform AES fallback
        using var aes = Aes.Create();
        aes.Key = SHA256.HashData(Entropy);
        aes.GenerateIV();
        using var encryptor = aes.CreateEncryptor();
        var cipher = encryptor.TransformFinalBlock(bytes, 0, bytes.Length);
        return $"aes:{Convert.ToBase64String(aes.IV)}:{Convert.ToBase64String(cipher)}";
    }

    public string Unprotect(string cipherText)
    {
        if (string.IsNullOrWhiteSpace(cipherText))
        {
            return string.Empty;
        }

        try
        {
            if (cipherText.StartsWith("dpapi:", StringComparison.Ordinal) &&
                RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var raw = Convert.FromBase64String(cipherText["dpapi:".Length..]);
                var decrypted = ProtectedData.Unprotect(raw, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(decrypted);
            }

            if (cipherText.StartsWith("aes:", StringComparison.Ordinal))
            {
                var parts = cipherText.Split(':');
                if (parts.Length == 3)
                {
                    using var aes = Aes.Create();
                    aes.Key = SHA256.HashData(Entropy);
                    aes.IV = Convert.FromBase64String(parts[1]);
                    using var decryptor = aes.CreateDecryptor();
                    var cipher = Convert.FromBase64String(parts[2]);
                    var plain = decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
                    return Encoding.UTF8.GetString(plain);
                }
            }
        }
        catch
        {
            return string.Empty;
        }

        return string.Empty;
    }

    public string Mask(string plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return string.Empty;
        if (plainText.Length <= 8) return new string('*', plainText.Length);
        return $"{plainText[..4]}••••{plainText[^4..]}";
    }
}
