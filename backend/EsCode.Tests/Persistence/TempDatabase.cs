using EsCode.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace EsCode.Tests.Persistence;

/// <summary>A throwaway SQLite file that is removed when the test finishes.</summary>
public sealed class TempDatabase : IDisposable
{
    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"escode-repo-test-{Guid.NewGuid():N}.db");

    public SqliteConnectionFactory CreateInitialized() => SqliteConnectionFactory.CreateInitialized(Path);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(Path + suffix); } catch (IOException) { }
        }
    }
}
