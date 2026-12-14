using EsCode.Application.Interfaces;
using EsCode.Infrastructure.Persistence;

namespace EsCode.Benchmarks.Running;

/// <summary>
/// Refuses to run unless the benchmark is isolated: the data directory the services resolved is the run's
/// own temp directory (never the user's default location) and the workspace lies below the temp root the
/// runner created.
/// </summary>
public static class IsolationGuard
{
    /// <summary>The per-user data directory of the installed application.</summary>
    public static string DefaultUserDataDirectory =>
        AppDataPaths.Resolve(null, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)).DataRoot;

    /// <exception cref="BenchmarkIsolationException">A directory is outside the run's temp root.</exception>
    public static void EnsureIsolated(string runRoot, BenchmarkSandbox sandbox, IAppDataPaths resolvedPaths) =>
        EnsureIsolated(runRoot, sandbox, resolvedPaths, Path.GetTempPath(), DefaultUserDataDirectory);

    /// <summary>Overload with the machine locations passed in, so every refusal can be tested.</summary>
    public static void EnsureIsolated(
        string runRoot,
        BenchmarkSandbox sandbox,
        IAppDataPaths resolvedPaths,
        string tempDirectory,
        string defaultUserDataDirectory)
    {
        if (!IsInside(runRoot, tempDirectory) ||
            !Path.GetFileName(TrimSeparators(runRoot)).StartsWith(BenchmarkRunRoot.DirectoryPrefix, StringComparison.Ordinal))
        {
            throw new BenchmarkIsolationException(
                "Refusing to run: the benchmark root is not a directory the runner created under the system temp directory.");
        }

        if (!resolvedPaths.IsOverridden)
        {
            throw new BenchmarkIsolationException(
                "Refusing to run: the application data directory was not overridden and would be the user's default location.");
        }

        var dataRoot = resolvedPaths.DataRoot;
        if (SamePath(dataRoot, defaultUserDataDirectory) ||
            IsInside(dataRoot, defaultUserDataDirectory) ||
            IsInside(defaultUserDataDirectory, dataRoot))
        {
            throw new BenchmarkIsolationException(
                "Refusing to run: the resolved application data directory is the user's default location.");
        }

        if (!SamePath(dataRoot, sandbox.DataDirectory) || !IsInside(dataRoot, runRoot))
        {
            throw new BenchmarkIsolationException(
                "Refusing to run: the resolved application data directory is not the benchmark's own temp data directory.");
        }

        if (!IsInside(sandbox.Workspace, runRoot))
        {
            throw new BenchmarkIsolationException(
                "Refusing to run: the workspace is not under the temp root the runner created.");
        }

        if (SamePath(sandbox.Workspace, dataRoot) || IsInside(sandbox.Workspace, dataRoot) || IsInside(dataRoot, sandbox.Workspace))
        {
            throw new BenchmarkIsolationException(
                "Refusing to run: the workspace and the application data directory must be separate directories.");
        }
    }

    /// <summary>True when <paramref name="path"/> is strictly below <paramref name="parent"/>.</summary>
    public static bool IsInside(string path, string parent)
    {
        var child = TrimSeparators(Path.GetFullPath(path));
        var root = TrimSeparators(Path.GetFullPath(parent));
        return child.Length > root.Length &&
               child.StartsWith(root, PathComparison) &&
               (child[root.Length] == Path.DirectorySeparatorChar || child[root.Length] == Path.AltDirectorySeparatorChar);
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="parent"/> or below it.</summary>
    public static bool IsSameOrInside(string path, string parent) => SamePath(path, parent) || IsInside(path, parent);

    private static bool SamePath(string a, string b) =>
        string.Equals(TrimSeparators(Path.GetFullPath(a)), TrimSeparators(Path.GetFullPath(b)), PathComparison);

    private static string TrimSeparators(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
}
