using EsCode.Application.Interfaces;
using EsCode.Infrastructure.Persistence;
using EsCode.Infrastructure.Security;
using Microsoft.Data.Sqlite;

namespace EsCode.Tests.Persistence;

/// <summary>A throwaway SQLite file that is removed when the test finishes.</summary>
public sealed class TempDatabase : IDisposable
{
    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"escode-repo-test-{Guid.NewGuid():N}.db");

    /// <summary>Directory for this test's secret master key, so tests never touch the user's Keychain or key file.</summary>
    public string KeyDirectory { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"escode-test-keys-{Guid.NewGuid():N}");

    public SqliteConnectionFactory CreateInitialized() => SqliteConnectionFactory.CreateInitialized(Path);

    public ISecretProtector CreateProtector() => LocalSecretProtector.CreateDefault(KeyDirectory);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(Path + suffix); } catch (IOException) { }
        }

        try { Directory.Delete(KeyDirectory, recursive: true); } catch (IOException) { }
    }
}
