using System.Diagnostics;
using EsCode.Infrastructure.Security;

namespace EsCode.Tests.Security;

/// <summary>
/// Exercises the Keychain store against a throwaway keychain file in a temp folder. The user's own keychains are
/// never searched or changed: every call names the temp keychain explicitly. Runs on macOS only.
/// </summary>
public sealed class MacKeychainSecretKeyStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"escode-test-kc-{Guid.NewGuid():N}");
    private readonly string _keychain;

    public MacKeychainSecretKeyStoreTests()
    {
        _keychain = Path.Combine(_directory, "test.keychain-db");
    }

    public void Dispose()
    {
        if (File.Exists(_keychain)) Security("delete-keychain", _keychain);
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
    }

    private static int Security(params string[] args)
    {
        var psi = new ProcessStartInfo("/usr/bin/security") { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        process.WaitForExit(15000);
        return process.ExitCode;
    }

    /// <summary>False where a throwaway keychain cannot be created (not macOS, or a sandboxed runner).</summary>
    private bool TryCreateKeychain()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        Directory.CreateDirectory(_directory);
        return Security("create-keychain", "-p", "synthetic-test-passphrase", _keychain) == 0;
    }

    [Fact]
    public void Key_IsCreatedOnce_AndReadBackByLaterInstances()
    {
        if (!TryCreateKeychain()) return;

        var first = new MacKeychainSecretKeyStore(_keychain, "EsCode.Test.MasterKey").GetOrCreateKey();
        var second = new MacKeychainSecretKeyStore(_keychain, "EsCode.Test.MasterKey").GetOrCreateKey();

        Assert.NotNull(first);
        Assert.Equal(32, first.Length);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Protector_UsesKeychainKey_AndCiphertextNamesTheStore()
    {
        if (!TryCreateKeychain()) return;
        var keyFiles = new KeyFileSecretKeyStore(Path.Combine(_directory, "keys"));
        var protector = new LocalSecretProtector([new MacKeychainSecretKeyStore(_keychain, "EsCode.Test.MasterKey"), keyFiles]);

        var cipherText = protector.Protect("synthetic-secret-for-tests-0002");

        Assert.StartsWith("v2:keychain:", cipherText);
        Assert.Equal("synthetic-secret-for-tests-0002", protector.Unprotect(cipherText));
        Assert.False(Directory.Exists(Path.Combine(_directory, "keys")), "the fallback key file must not be created");
        // Without the keychain the ciphertext is useless.
        Assert.Equal(string.Empty, new LocalSecretProtector([keyFiles]).Unprotect(cipherText));
    }

    [Fact]
    public void UnavailableKeychain_FallsBackToTheKeyFile()
    {
        if (!OperatingSystem.IsMacOS()) return;
        Directory.CreateDirectory(_directory);
        var missing = new MacKeychainSecretKeyStore(Path.Combine(_directory, "does-not-exist.keychain-db"), "EsCode.Test.MasterKey");
        var protector = new LocalSecretProtector([missing, new KeyFileSecretKeyStore(Path.Combine(_directory, "keys"))]);

        var cipherText = protector.Protect("synthetic-secret-for-tests-0003");

        Assert.StartsWith("v2:file:", cipherText);
        Assert.Equal("synthetic-secret-for-tests-0003", protector.Unprotect(cipherText));
    }
}
