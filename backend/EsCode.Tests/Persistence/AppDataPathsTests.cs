using EsCode.Application.Interfaces;
using EsCode.Infrastructure;
using EsCode.Infrastructure.Persistence;
using EsCode.Tests.Api;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Persistence;

/// <summary>
/// Where application data goes. Only path resolution and temp directories are exercised: nothing here
/// creates, reads or deletes anything in the real per-user data directory.
/// </summary>
public sealed class AppDataPathsTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "escode-paths-" + Guid.NewGuid().ToString("N"));
    private readonly string _fakeLocalAppData = Path.Combine(Path.GetTempPath(), "escode-fake-appdata-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var directory in new[] { _temp, _fakeLocalAppData })
        {
            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void WithoutOverride_TheDefaultLocationIsUnchanged()
    {
        var paths = AppDataPaths.Resolve(null, _fakeLocalAppData);

        Assert.False(paths.IsOverridden);
        Assert.Equal(Path.Combine(_fakeLocalAppData, "EsCode"), paths.DataRoot);
        Assert.Equal(Path.Combine(_fakeLocalAppData, "EsCode", "index"), paths.IndexDirectory);
        Assert.False(Directory.Exists(_fakeLocalAppData)); // resolving creates nothing
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankOverride_IsIgnored(string value)
    {
        Assert.False(AppDataPaths.Resolve(value, _fakeLocalAppData).IsOverridden);
    }

    [Fact]
    public void WithOverride_EverythingIsBelowIt_AndNothingIsCreatedInTheDefaultLocation()
    {
        var paths = AppDataPaths.Resolve(_temp, _fakeLocalAppData);

        Assert.True(paths.IsOverridden);
        Assert.Equal(_temp, paths.DataRoot);
        Assert.Equal(Path.Combine(_temp, "index"), paths.IndexDirectory);

        // The default code path of the state database, driven through the override.
        var factory = SqliteConnectionFactory.CreateInitialized(null, paths);
        paths.EnsureIndexDirectory();

        Assert.Equal(Path.Combine(_temp, "escode_state.db"), factory.DatabasePath);
        Assert.True(File.Exists(factory.DatabasePath));
        Assert.True(Directory.Exists(paths.IndexDirectory));
        Assert.False(Directory.Exists(_fakeLocalAppData)); // the stand-in for the default location stayed untouched
    }

    [Fact]
    public void ExplicitDatabasePath_StillWinsOverTheDataDirectory()
    {
        var paths = AppDataPaths.Resolve(_temp, _fakeLocalAppData);
        var custom = Path.Combine(_temp, "elsewhere", "custom.db");

        var factory = new SqliteConnectionFactory(custom, paths);

        Assert.Equal(custom, factory.DatabasePath);
        Assert.False(File.Exists(Path.Combine(_temp, "escode_state.db")));
    }

    [Fact]
    public void RelativeOverride_IsRejected()
    {
        var error = Assert.Throws<InvalidOperationException>(() => AppDataPaths.Resolve("relative/dir", _fakeLocalAppData));
        Assert.Contains(AppDataPaths.EnvironmentVariable, error.Message);
    }

    [Fact]
    public void OverrideDirectory_IsCreatedForTheOwnerOnly()
    {
        if (OperatingSystem.IsWindows()) return; // no POSIX permission bits

        var paths = AppDataPaths.Resolve(_temp, _fakeLocalAppData);
        paths.EnsureIndexDirectory();

        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Assert.Equal(ownerOnly, File.GetUnixFileMode(paths.DataRoot));
        Assert.Equal(ownerOnly, File.GetUnixFileMode(paths.IndexDirectory));
    }

    [Fact]
    public void CustomDatabasePath_PutsTheDataDirectoryNextToThatDatabase()
    {
        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(_temp, "state.db"));
        using var provider = services.BuildServiceProvider();

        var paths = provider.GetRequiredService<IAppDataPaths>();

        Assert.True(paths.IsOverridden);
        Assert.Equal(_temp, paths.DataRoot);
    }

    [Fact]
    public void ApiTestHost_UsesItsOwnTempDataDirectory()
    {
        using var factory = new EsCodeApiFactory();
        using var client = factory.CreateClient();

        var paths = factory.Services.GetRequiredService<IAppDataPaths>();
        var database = factory.Services.GetRequiredService<SqliteConnectionFactory>();

        Assert.True(paths.IsOverridden);
        Assert.Equal(factory.DataDirectory, paths.DataRoot);
        Assert.StartsWith(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), paths.DataRoot, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), database.DatabasePath, StringComparison.OrdinalIgnoreCase);
    }
}
