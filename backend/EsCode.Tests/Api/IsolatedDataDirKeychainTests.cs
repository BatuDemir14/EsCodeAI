using EsCode.Application.Interfaces;
using EsCode.Infrastructure;
using EsCode.Infrastructure.Persistence;
using EsCode.Infrastructure.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EsCode.Tests.Api;

/// <summary>
/// Issue #19: an isolated data directory (ESCODE_DATA_DIR, packaged smoke tests) keeps the master key in a file in that
/// directory and never touches the macOS login Keychain.
/// </summary>
public sealed class IsolatedDataDirKeychainTests
{
    [Fact]
    public void ExplicitDataDirectory_UsesOnlyTheKeyFile()
    {
        var protector = LocalSecretProtector.CreateDefault(Path.Combine(Path.GetTempPath(), "escode-iso-" + Guid.NewGuid().ToString("N")));

        Assert.All(protector.KeyStores, store => Assert.IsType<KeyFileSecretKeyStore>(store));
        Assert.DoesNotContain(protector.KeyStores, store => store is MacKeychainSecretKeyStore);
    }

    [Fact]
    public void OverriddenAppDataPaths_GiveAProtectorWithoutTheKeychain()
    {
        var dir = Path.Combine(Path.GetTempPath(), "escode-iso-" + Guid.NewGuid().ToString("N"));
        var services = new ServiceCollection();
        services.AddEsCodeCore();
        services.RemoveAll<IAppDataPaths>();
        services.AddSingleton<IAppDataPaths>(AppDataPaths.Resolve(dir, "/unused"));
        using var provider = services.BuildServiceProvider();

        var protector = Assert.IsType<LocalSecretProtector>(provider.GetRequiredService<ISecretProtector>());

        Assert.DoesNotContain(protector.KeyStores, store => store is MacKeychainSecretKeyStore);
    }
}
