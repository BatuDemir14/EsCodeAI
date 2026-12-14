using EsCode.Benchmarks.Verification;
using Microsoft.Data.Sqlite;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// The temp root of one benchmark run. Every data directory and workspace the runner uses is created below
/// it, and it is deleted when the run ends.
/// </summary>
public sealed class BenchmarkRunRoot : IDisposable
{
    public const string DirectoryPrefix = "escode-bench-";

    private int _counter;

    private BenchmarkRunRoot(string path) => Path = path;

    public string Path { get; }

    public static BenchmarkRunRoot Create()
    {
        var path = System.IO.Path.Combine(
            System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()),
            DirectoryPrefix + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(path);
        return new BenchmarkRunRoot(path);
    }

    /// <summary>A fresh data directory, workspace and scratch directory for one task run.</summary>
    public BenchmarkSandbox CreateSandbox(string label)
    {
        var safeLabel = new string(label.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
        var root = System.IO.Path.Combine(Path, $"t{Interlocked.Increment(ref _counter):D2}-{safeLabel}");
        var sandbox = new BenchmarkSandbox(
            root,
            System.IO.Path.Combine(root, "data"),
            System.IO.Path.Combine(root, "ws"),
            System.IO.Path.Combine(root, "scratch"));
        Directory.CreateDirectory(sandbox.DataDirectory);
        Directory.CreateDirectory(sandbox.Workspace);
        Directory.CreateDirectory(sandbox.ScratchDirectory);
        return sandbox;
    }

    /// <summary>Deletes a directory below the run root; SQLite pools are closed first so Windows can delete the files.</summary>
    public static void DeleteDirectory(string directory)
    {
        SqliteConnection.ClearAllPools();
        for (int attempt = 0; attempt < 5 && Directory.Exists(directory); attempt++)
        {
            try
            {
                SafeDelete.DeleteTree(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(150 * (attempt + 1));
            }
        }
    }

    public void Dispose() => DeleteDirectory(Path);
}
