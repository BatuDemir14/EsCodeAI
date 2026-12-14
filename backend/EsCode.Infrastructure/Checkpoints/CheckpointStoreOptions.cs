namespace EsCode.Infrastructure.Checkpoints;

/// <summary>
/// Where checkpoint snapshots are kept and the limits they obey. The root directory is the only place the
/// checkpoint store writes to outside a restore, so tests point it at a temp directory.
/// </summary>
public sealed class CheckpointStoreOptions
{
    public const string DirectoryName = "checkpoints";
    public const long DefaultMaxFileBytes = 5 * 1024 * 1024;

    /// <summary>Holds one sub-directory per workspace root (named after a hash of its path) with that root's shadow repository.</summary>
    public required string RootDirectory { get; init; }

    public bool Enabled { get; init; } = true;

    /// <summary>The Git executable, resolved through PATH.</summary>
    public string GitExecutable { get; init; } = "git";

    /// <summary>Larger files are neither snapshotted nor touched by a restore.</summary>
    public long MaxFileBytes { get; init; } = DefaultMaxFileBytes;

    /// <summary>Upper bound for a single Git invocation; a snapshot that exceeds it is abandoned.</summary>
    public TimeSpan GitTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Limit for the commands that list and hash the whole work tree while a snapshot is taken. The first snapshot of a
    /// large folder hashes every file and can take far longer than other commands, notably on Windows.
    /// </summary>
    public TimeSpan SnapshotGitTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Checkpoints older than this are pruned.</summary>
    public TimeSpan Retention { get; init; } = TimeSpan.FromDays(30);

    /// <summary>Pruning runs at most this often, piggybacked on a snapshot.</summary>
    public TimeSpan PruneInterval { get; init; } = TimeSpan.FromHours(6);

    /// <summary>
    /// Called with the absolute path of every file right before a restore deletes or writes it. Exists so tests
    /// can make a restore fail midway; production leaves it null.
    /// </summary>
    public Action<string>? BeforeApplyFile { get; init; }

    /// <summary>
    /// The default location: a <c>checkpoints</c> folder next to the state database, so it follows the database
    /// wherever that lives (application data normally, a temp directory in tests).
    /// </summary>
    public static CheckpointStoreOptions NextToDatabase(string databasePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath))
            ?? throw new ArgumentException("Database path has no directory.", nameof(databasePath));
        return new CheckpointStoreOptions { RootDirectory = Path.Combine(directory, DirectoryName) };
    }
}
