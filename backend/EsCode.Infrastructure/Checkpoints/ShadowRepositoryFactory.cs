using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using EsCode.Application.Services.Rules;

namespace EsCode.Infrastructure.Checkpoints;

/// <summary>Maps a workspace root to its shadow repository and serialises work on each one.</summary>
public sealed class ShadowRepositoryFactory
{
    private readonly ShadowGitRunner _git;
    private readonly CheckpointStoreOptions _options;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);

    public ShadowRepositoryFactory(ShadowGitRunner git, CheckpointStoreOptions options)
    {
        _git = git;
        _options = options;
    }

    /// <summary>
    /// The shadow repository for a root, or null with the reason when the folder cannot be checkpointed:
    /// it does not exist, is a whole drive or the user's home folder, or contains the checkpoint store itself.
    /// </summary>
    public ShadowRepository? TryOpen(string rootPath, out string reason)
    {
        reason = string.Empty;
        var real = string.IsNullOrWhiteSpace(rootPath) || !Path.IsPathFullyQualified(rootPath)
            ? null
            : WorkspacePathGuard.ResolveRealPath(rootPath);
        if (real is null || !Directory.Exists(real))
        {
            reason = $"klasör bulunamadı ({rootPath})";
            return null;
        }

        real = Path.TrimEndingDirectorySeparator(real);
        var home = WorkspacePathGuard.ResolveRealPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (Path.GetPathRoot(real) is { } drive && Path.TrimEndingDirectorySeparator(drive) == real
            || real.Length == 0
            || (home is not null && SamePath(Path.TrimEndingDirectorySeparator(home), real)))
        {
            reason = "klasör çok geniş (sürücü kökü veya kullanıcı klasörü)";
            return null;
        }

        var store = WorkspacePathGuard.ResolveRealPath(_options.RootDirectory) ?? Path.GetFullPath(_options.RootDirectory);
        if (WorkspacePathGuard.IsInside(real, store))
        {
            reason = "klasör uygulama verisini içeriyor";
            return null;
        }

        return new ShadowRepository(_git, _options, real, KeyFor(real));
    }

    /// <summary>Takes the locks of the given repositories in a fixed order; dispose the result to release them.</summary>
    public async Task<IDisposable> LockAsync(IEnumerable<ShadowRepository> repositories, CancellationToken ct)
    {
        var held = new List<SemaphoreSlim>();
        try
        {
            foreach (var key in repositories.Select(r => r.Key).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
            {
                var gate = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
                await gate.WaitAsync(ct);
                held.Add(gate);
            }
            return new Releaser(held);
        }
        catch
        {
            foreach (var gate in held) gate.Release();
            throw;
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a, b, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    private static string KeyFor(string realRoot)
    {
        var normalized = OperatingSystem.IsLinux() ? realRoot : realRoot.ToUpperInvariant();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..32];
    }

    private sealed class Releaser(List<SemaphoreSlim> held) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            foreach (var gate in held) gate.Release();
        }
    }
}
