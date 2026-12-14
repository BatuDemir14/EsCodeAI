using System.Security.Cryptography;

namespace EsCode.Benchmarks.Running;

/// <summary>Content hashes of the files in a workspace, to count what the agent changed.</summary>
public sealed class WorkspaceSnapshot
{
    /// <summary>Folders that are tooling output, not the agent's work.</summary>
    public static readonly IReadOnlySet<string> IgnoredDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".escode", ".git", "node_modules", "__pycache__", Definitions.VerificationSpec.HiddenDirectoryName
    };

    private readonly Dictionary<string, string> _hashes;

    private WorkspaceSnapshot(Dictionary<string, string> hashes) => _hashes = hashes;

    public static bool IsIgnoredDirectory(string name) => IgnoredDirectories.Contains(name);

    public static WorkspaceSnapshot Capture(string workspace)
    {
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        Collect(workspace, workspace, hashes);
        return new WorkspaceSnapshot(hashes);
    }

    /// <summary>Workspace-relative paths (with '/') that were added, changed or deleted since <paramref name="before"/>.</summary>
    public IReadOnlyList<string> ChangedSince(WorkspaceSnapshot before)
    {
        var changed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (path, hash) in _hashes)
        {
            if (!before._hashes.TryGetValue(path, out var old) || old != hash)
            {
                changed.Add(path);
            }
        }
        foreach (var path in before._hashes.Keys)
        {
            if (!_hashes.ContainsKey(path))
            {
                changed.Add(path);
            }
        }
        return changed.ToList();
    }

    private static void Collect(string root, string directory, Dictionary<string, string> hashes)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (Verification.DirectoryCopy.IsLink(file))
            {
                // Recorded as a change, never read: the target may be anywhere.
                hashes[Path.GetRelativePath(root, file).Replace('\\', '/')] = "link";
                continue;
            }

            try
            {
                using var stream = File.OpenRead(file);
                hashes[Path.GetRelativePath(root, file).Replace('\\', '/')] = Convert.ToHexString(SHA256.HashData(stream));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file that vanished or is locked is not counted.
            }
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (Verification.DirectoryCopy.IsLink(child))
            {
                hashes[Path.GetRelativePath(root, child).Replace('\\', '/')] = "link";
            }
            else if (!IsIgnoredDirectory(Path.GetFileName(child)))
            {
                Collect(root, child, hashes);
            }
        }
    }
}
