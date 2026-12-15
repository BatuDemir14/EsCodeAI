using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using EsCode.Application.Interfaces;

using EsCode.Infrastructure.Persistence;

namespace EsCode.Infrastructure.Security;

/// <summary>
/// Encrypts provider API keys at rest. Windows: DPAPI for the current user (<c>dpapi:</c>). macOS / Linux:
/// AES-256-GCM with a random per-user master key from an <see cref="ISecretKeyStore"/> — the Keychain on macOS,
/// a 0600 key file otherwise — written as <c>v2:&lt;store&gt;:&lt;base64(nonce|tag|cipher)&gt;</c>.
/// Old <c>aes:</c> records (key embedded in the source) are still readable and reported by
/// <see cref="NeedsReprotect"/> so callers re-encrypt them.
/// </summary>
public sealed class LocalSecretProtector : ISecretProtector
{
    private const string DpapiPrefix = "dpapi:";
    private const string V2Prefix = "v2:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("EsCode.IDE.SecretEntropy.v1");
    private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("EsCode.Secret.v2");

    private readonly IReadOnlyList<ISecretKeyStore> _keyStores;

    /// <param name="keyStores">In order of preference; the first one that yields a key encrypts new secrets.</param>
    public LocalSecretProtector(IReadOnlyList<ISecretKeyStore> keyStores)
    {
        _keyStores = keyStores;
    }

    /// <summary>
    /// The protector for this machine. With <paramref name="dataDirectory"/> (tests, custom database location) the
    /// master key lives in a key file in that directory; without it, in the Keychain on macOS with the key file in
    /// the app data directory as fallback, and in that key file on Linux.
    /// </summary>
    public static LocalSecretProtector CreateDefault(string? dataDirectory = null)
    {
        var stores = new List<ISecretKeyStore>();
        if (dataDirectory is null && OperatingSystem.IsMacOS())
        {
            stores.Add(new MacKeychainSecretKeyStore());
        }

        stores.Add(new KeyFileSecretKeyStore(dataDirectory ?? AppDataPaths.Resolve(
            null, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)).DataRoot));
        return new LocalSecretProtector(stores);
    }

    /// <summary>The key stores in the order they are tried (tests: an explicit data directory never uses the Keychain).</summary>
    internal IReadOnlyList<ISecretKeyStore> KeyStores => _keyStores;

    public string Protect(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        var bytes = Encoding.UTF8.GetBytes(plainText);
        if (OperatingSystem.IsWindows())
        {
            return DpapiPrefix + Convert.ToBase64String(DpapiProtect(bytes));
        }

        foreach (var store in _keyStores)
        {
            var key = store.GetOrCreateKey();
            if (key is null) continue;

            var payload = new byte[NonceSize + TagSize + bytes.Length];
            var nonce = payload.AsSpan(0, NonceSize);
            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, bytes, payload.AsSpan(NonceSize + TagSize), payload.AsSpan(NonceSize, TagSize), AssociatedData);
            return $"{V2Prefix}{store.Tag}:{Convert.ToBase64String(payload)}";
        }

        throw new InvalidOperationException(
            "No secret key store is available (Keychain locked and key file not writable?); the secret was not saved.");
    }

    public string Unprotect(string cipherText)
    {
        if (string.IsNullOrWhiteSpace(cipherText))
        {
            return string.Empty;
        }

        try
        {
            if (cipherText.StartsWith(V2Prefix, StringComparison.Ordinal))
            {
                return UnprotectV2(cipherText) ?? string.Empty;
            }

            if (cipherText.StartsWith(DpapiPrefix, StringComparison.Ordinal) && OperatingSystem.IsWindows())
            {
                var raw = Convert.FromBase64String(cipherText[DpapiPrefix.Length..]);
                return Encoding.UTF8.GetString(DpapiUnprotect(raw));
            }

            if (LegacyAesSecretCipher.IsLegacy(cipherText))
            {
                return LegacyAesSecretCipher.TryDecrypt(cipherText) ?? string.Empty;
            }
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return string.Empty;
        }

        return string.Empty;
    }

    public bool NeedsReprotect(string cipherText) => LegacyAesSecretCipher.IsLegacy(cipherText);

    public string Mask(string plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return string.Empty;
        if (plainText.Length <= 8) return new string('*', plainText.Length);
        return $"{plainText[..4]}••••{plainText[^4..]}";
    }

    private string? UnprotectV2(string cipherText)
    {
        var parts = cipherText.Split(':');
        if (parts.Length != 3)
        {
            return null;
        }

        var key = _keyStores.FirstOrDefault(s => s.Tag == parts[1])?.GetOrCreateKey();
        var payload = Convert.FromBase64String(parts[2]);
        if (key is null || payload.Length < NonceSize + TagSize)
        {
            return null;
        }

        var plain = new byte[payload.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(
            payload.AsSpan(0, NonceSize),
            payload.AsSpan(NonceSize + TagSize),
            payload.AsSpan(NonceSize, TagSize),
            plain,
            AssociatedData);
        return Encoding.UTF8.GetString(plain);
    }

    [SupportedOSPlatform("windows")]
    private static byte[] DpapiProtect(byte[] bytes)
        => ProtectedData.Protect(bytes, DpapiEntropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] DpapiUnprotect(byte[] bytes)
        => ProtectedData.Unprotect(bytes, DpapiEntropy, DataProtectionScope.CurrentUser);
}
