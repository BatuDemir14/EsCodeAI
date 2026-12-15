using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EsCode.Domain.Entities;
using EsCode.Infrastructure.Persistence;
using EsCode.Infrastructure.Security;
using EsCode.Tests.Persistence;

namespace EsCode.Tests.Security;

/// <summary>Secret storage on macOS / Linux (issue #4). Every secret here is synthetic; keys live in temp folders.</summary>
public sealed class LocalSecretProtectorTests : IDisposable
{
    private const string Secret = "synthetic-secret-for-tests-0001";

    private static readonly JsonSerializerOptions CamelCase = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly TempDatabase _temp = new();

    public void Dispose() => _temp.Dispose();

    private LocalSecretProtector NewProtector() => LocalSecretProtector.CreateDefault(_temp.KeyDirectory);

    /// <summary>The scheme this issue replaces, reproduced independently: AES-CBC keyed from a constant in the source.</summary>
    private static string LegacyEncrypt(string plainText)
    {
        using var aes = Aes.Create();
        aes.Key = SHA256.HashData(Encoding.UTF8.GetBytes("EsCode.IDE.SecretEntropy.v1"));
        aes.GenerateIV();
        using var encryptor = aes.CreateEncryptor();
        var bytes = Encoding.UTF8.GetBytes(plainText);
        var cipher = encryptor.TransformFinalBlock(bytes, 0, bytes.Length);
        return $"aes:{Convert.ToBase64String(aes.IV)}:{Convert.ToBase64String(cipher)}";
    }

    [Fact]
    public void ProtectThenUnprotect_RoundTrips_AndNeverContainsThePlaintext()
    {
        var protector = NewProtector();

        var first = protector.Protect(Secret);
        var second = protector.Protect(Secret);

        Assert.Equal(Secret, protector.Unprotect(first));
        Assert.Equal(Secret, protector.Unprotect(second));
        Assert.NotEqual(first, second);
        Assert.DoesNotContain(Secret, first);
        Assert.False(protector.NeedsReprotect(first));
        Assert.Equal(string.Empty, protector.Protect(string.Empty));
        Assert.Equal(string.Empty, protector.Unprotect(string.Empty));
    }

    [Fact]
    public void NewSecret_CannotBeDecryptedWithTheEmbeddedKey_OrWithoutTheMasterKey()
    {
        if (OperatingSystem.IsWindows()) return; // Windows keeps DPAPI, which never used the embedded key
        var cipherText = NewProtector().Protect(Secret);

        Assert.StartsWith("v2:file:", cipherText);
        Assert.False(LegacyAesSecretCipher.IsLegacy(cipherText));

        // The old algorithm with the embedded key, applied to the new payload in every plausible framing.
        var payload = Convert.FromBase64String(cipherText.Split(':')[2]);
        foreach (var ivLength in new[] { 12, 16 })
        {
            var forged = $"aes:{Convert.ToBase64String(payload[..16])}:{Convert.ToBase64String(payload[ivLength..])}";
            Assert.NotEqual(Secret, LegacyAesSecretCipher.TryDecrypt(forged));
        }

        // A protector without the key file (other user, copied database) gets nothing.
        using var other = new TempDatabase();
        Assert.Equal(string.Empty, LocalSecretProtector.CreateDefault(other.KeyDirectory).Unprotect(cipherText));
        Assert.Equal(string.Empty, new LocalSecretProtector([]).Unprotect(cipherText));
    }

    [Fact]
    public void MasterKey_IsRandomPerDirectory_Persisted_AndOwnerOnly()
    {
        if (OperatingSystem.IsWindows()) return;
        var cipherText = NewProtector().Protect(Secret);
        var keyFile = Path.Combine(_temp.KeyDirectory, KeyFileSecretKeyStore.FileName);

        Assert.Equal(32, new FileInfo(keyFile).Length);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(keyFile));
        Assert.Equal(Secret, NewProtector().Unprotect(cipherText)); // a new process finds the same key

        using var other = new TempDatabase();
        LocalSecretProtector.CreateDefault(other.KeyDirectory).Protect(Secret);
        Assert.NotEqual(
            File.ReadAllBytes(keyFile),
            File.ReadAllBytes(Path.Combine(other.KeyDirectory, KeyFileSecretKeyStore.FileName)));
        Assert.Empty(Directory.GetFiles(_temp.KeyDirectory, "*.tmp"));
    }

    [Fact]
    public void KeyFileWithLoosePermissions_IsTightenedOnRead()
    {
        if (OperatingSystem.IsWindows()) return;
        var cipherText = NewProtector().Protect(Secret);
        var keyFile = Path.Combine(_temp.KeyDirectory, KeyFileSecretKeyStore.FileName);
        File.SetUnixFileMode(keyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        Assert.Equal(Secret, NewProtector().Unprotect(cipherText));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(keyFile));
    }

    [Fact]
    public void DamagedKeyFile_IsNotOverwritten_AndProtectFailsLoudly()
    {
        if (OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(_temp.KeyDirectory);
        var keyFile = Path.Combine(_temp.KeyDirectory, KeyFileSecretKeyStore.FileName);
        File.WriteAllBytes(keyFile, [1, 2, 3]);

        Assert.Throws<InvalidOperationException>(() => NewProtector().Protect(Secret));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(keyFile));
    }

    [Fact]
    public void LegacyRecord_StillDecrypts_AndIsFlaggedForReprotection()
    {
        var protector = NewProtector();
        var legacy = LegacyEncrypt(Secret);

        Assert.True(protector.NeedsReprotect(legacy));
        Assert.Equal(Secret, protector.Unprotect(legacy));
    }

    [Fact]
    public async Task LegacyRecord_IsMigratedToTheNewSchemeOnFirstRead()
    {
        var db = _temp.CreateInitialized();
        var legacy = LegacyEncrypt(Secret);
        InsertLegacyProvider(db, legacy);
        var updatedAtBefore = ReadColumn(db, "updated_at");

        var repo = new SettingsRepository(db, NewProtector());
        var provider = await repo.GetProviderAsync("p-legacy");

        Assert.NotNull(provider);
        Assert.NotEqual(legacy, provider.EncryptedApiKey);
        Assert.False(LegacyAesSecretCipher.IsLegacy(provider.EncryptedApiKey));
        var storedJson = ReadColumn(db, "json_value");
        Assert.DoesNotContain("aes:", storedJson);
        Assert.DoesNotContain(Secret, storedJson);
        Assert.Contains(OperatingSystem.IsWindows() ? "dpapi:" : "v2:file:", storedJson);
        Assert.Equal(updatedAtBefore, ReadColumn(db, "updated_at"));

        // Still readable after the migration, also by a fresh repository.
        Assert.Equal(Secret, await repo.GetDecryptedApiKeyAsync("p-legacy"));
        Assert.Equal(Secret, await new SettingsRepository(db, NewProtector()).GetDecryptedApiKeyAsync("p-legacy"));
    }

    [Fact]
    public async Task LegacyRecord_IsKept_WhenReprotectionIsImpossible()
    {
        if (OperatingSystem.IsWindows()) return;
        var db = _temp.CreateInitialized();
        var legacy = LegacyEncrypt(Secret);
        InsertLegacyProvider(db, legacy);

        var repo = new SettingsRepository(db, new LocalSecretProtector([])); // no key store available

        Assert.Equal(Secret, await repo.GetDecryptedApiKeyAsync("p-legacy"));
        Assert.Equal(legacy, (await repo.GetProviderAsync("p-legacy"))!.EncryptedApiKey);
        Assert.Contains("aes:", ReadColumn(db, "json_value"));
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("v2")]
    [InlineData("v2:file")]
    [InlineData("v2:file:")]
    [InlineData("v2:file:not-base64!!")]
    [InlineData("v2:file:AAAA")]
    [InlineData("v2:unknown-store:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("v2:file:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("aes:")]
    [InlineData("aes:only-one-part")]
    [InlineData("aes:not-base64!!:not-base64!!")]
    [InlineData("aes:AAAAAAAAAAAAAAAAAAAAAA==:AAAA")]
    [InlineData("aes:AAAA:AAAAAAAAAAAAAAAAAAAAAA==")]
    [InlineData("dpapi:not-base64!!")]
    [InlineData("dpapi:AAAA")]
    public void CorruptInput_ReturnsEmptyString(string cipherText)
        => Assert.Equal(string.Empty, NewProtector().Unprotect(cipherText));

    [Fact]
    public void TamperedCiphertext_ReturnsEmptyString()
    {
        if (OperatingSystem.IsWindows()) return;
        var protector = NewProtector();
        var parts = protector.Protect(Secret).Split(':');
        var payload = Convert.FromBase64String(parts[2]);

        for (var i = 0; i < payload.Length; i += 7)
        {
            var tampered = (byte[])payload.Clone();
            tampered[i] ^= 0x01;
            Assert.Equal(string.Empty, protector.Unprotect($"v2:file:{Convert.ToBase64String(tampered)}"));
        }
    }

    private static void InsertLegacyProvider(SqliteConnectionFactory db, string legacyCipherText)
    {
        var provider = new LlmProviderConfig
        {
            Id = "p-legacy",
            Name = "Legacy",
            BaseUrl = "http://localhost:1",
            EncryptedApiKey = legacyCipherText
        };
        var json = JsonSerializer.Serialize(provider, CamelCase);

        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO llm_providers (id, json_value, updated_at) VALUES ('p-legacy', $json, '2020-01-01T00:00:00.0000000Z');";
        cmd.Parameters.AddWithValue("$json", json);
        cmd.ExecuteNonQuery();
    }

    private static string ReadColumn(SqliteConnectionFactory db, string column)
    {
        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {column} FROM llm_providers WHERE id = 'p-legacy';";
        return Convert.ToString(cmd.ExecuteScalar())!;
    }
}
