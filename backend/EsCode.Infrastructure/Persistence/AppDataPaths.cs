using EsCode.Application.Interfaces;

namespace EsCode.Infrastructure.Persistence;

/// <summary>
/// Resolves the application data directory: the <c>ESCODE_DATA_DIR</c> environment variable when it is set
/// (an absolute path), otherwise the per-user default <c>&lt;LocalApplicationData&gt;/EsCode</c>.
/// </summary>
public sealed class AppDataPaths : IAppDataPaths
{
    public const string EnvironmentVariable = "ESCODE_DATA_DIR";

    private const string ApplicationFolder = "EsCode";
    private const string IndexFolder = "index";

    public AppDataPaths(string dataRoot, bool isOverridden)
    {
        if (string.IsNullOrWhiteSpace(dataRoot) || !Path.IsPathFullyQualified(dataRoot))
        {
            throw new ArgumentException($"The data directory must be an absolute path, got '{dataRoot}'.", nameof(dataRoot));
        }

        DataRoot = Path.GetFullPath(dataRoot);
        IsOverridden = isOverridden;
    }

    public string DataRoot { get; }

    public bool IsOverridden { get; }

    public string IndexDirectory => Path.Combine(DataRoot, IndexFolder);

    /// <summary>The paths for this process, from the environment.</summary>
    public static AppDataPaths FromEnvironment() =>
        Resolve(
            Environment.GetEnvironmentVariable(EnvironmentVariable),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>
    /// Pure resolution, touching no directory: <paramref name="overrideValue"/> wins when it is not blank,
    /// otherwise the default below <paramref name="localApplicationData"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The override is not an absolute path.</exception>
    public static AppDataPaths Resolve(string? overrideValue, string localApplicationData)
    {
        if (string.IsNullOrWhiteSpace(overrideValue))
        {
            return new AppDataPaths(Path.Combine(localApplicationData, ApplicationFolder), isOverridden: false);
        }

        var trimmed = overrideValue.Trim();
        if (!Path.IsPathFullyQualified(trimmed))
        {
            throw new InvalidOperationException(
                $"{EnvironmentVariable} must be an absolute path, got '{trimmed}'.");
        }

        return new AppDataPaths(trimmed, isOverridden: true);
    }

    public string EnsureDataRoot()
    {
        CreateDirectory(DataRoot);
        return DataRoot;
    }

    public string EnsureIndexDirectory()
    {
        EnsureDataRoot();
        CreateDirectory(IndexDirectory);
        return IndexDirectory;
    }

    /// <summary>
    /// The default location is created the way it always was. An explicitly chosen directory, and everything
    /// below either, is created for the owner only where the operating system has such permissions.
    /// </summary>
    private void CreateDirectory(string path)
    {
        if (Directory.Exists(path)) return;

        bool ownerOnly = IsOverridden || !string.Equals(path, DataRoot, StringComparison.Ordinal);
        if (ownerOnly && !OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        else
        {
            Directory.CreateDirectory(path);
        }
    }
}
