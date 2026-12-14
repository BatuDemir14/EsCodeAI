using System.Text;
using EsCode.Application.Models;
using EsCode.Application.Services.Rules;

namespace EsCode.Infrastructure.Checkpoints;

/// <summary>
/// Applies a <see cref="RootRestorePlan"/> to disk. Every path is rebuilt segment by segment below the real
/// root and refused when a segment is a symbolic link, so nothing outside the root is ever written or deleted;
/// a symbolic link stored in the snapshot is recreated as a link, never followed.
/// </summary>
public static class RestoreApplier
{
    /// <param name="filesDirectory">Staging folder holding the checkpoint's version of every regular file to write.</param>
    /// <param name="linkTargets">Target text of every symbolic link to recreate, by relative path.</param>
    /// <exception cref="IOException">A file could not be deleted or written; files handled before it stay changed.</exception>
    public static void Apply(
        RootRestorePlan plan,
        string filesDirectory,
        IReadOnlyDictionary<string, string> linkTargets,
        Action<string>? beforeApplyFile)
    {
        var root = plan.Repository.RootPath;

        foreach (var file in plan.Files.Where(f => f.Change == CheckpointFileChange.Delete))
        {
            var full = Resolve(root, file.Path, createParents: false);
            if (full is null) continue;
            beforeApplyFile?.Invoke(full);
            RemoveEntry(full);
            RemoveEmptyParents(root, full);
        }

        foreach (var file in plan.Files.Where(f => f.Change != CheckpointFileChange.Delete))
        {
            var full = Resolve(root, file.Path, createParents: true)!;
            beforeApplyFile?.Invoke(full);
            if (!RestorePlanner.IsLink(full) && Directory.Exists(full))
            {
                RemoveEmptyTree(full);
            }

            if (file.Mode == ShadowRawChange.SymlinkMode)
            {
                RemoveEntry(full);
                File.CreateSymbolicLink(full, linkTargets[file.Path]);
                continue;
            }

            // A link or leftover folder is removed first; a regular file is replaced in one step.
            if (RestorePlanner.IsLink(full) || Directory.Exists(full)) RemoveEntry(full);
            else if (File.Exists(full)) File.SetAttributes(full, FileAttributes.Normal);
            File.Move(Path.Combine(filesDirectory, file.Path.Replace('/', Path.DirectorySeparatorChar)), full, overwrite: true);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(full, file.Mode == ShadowRawChange.ExecutableMode
                    ? File.GetUnixFileMode(full) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute
                    : File.GetUnixFileMode(full) & ~(UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute));
            }
        }
    }

    /// <summary>Reads the target of every symbolic link the plan recreates (stored as the blob's text).</summary>
    public static async Task<Dictionary<string, string>> ReadLinkTargetsAsync(RootRestorePlan plan, CancellationToken ct)
    {
        var targets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in plan.Files.Where(f => f.Mode == ShadowRawChange.SymlinkMode))
        {
            targets[file.Path] = Encoding.UTF8.GetString(await plan.Repository.ReadBlobAsync(file.Sha, ct));
        }
        return targets;
    }

    /// <summary>
    /// The absolute path for a snapshot path, or null when a deletion has nothing to delete because a parent
    /// folder is gone. Throws when the path would leave the root or pass through a link or a file.
    /// </summary>
    private static string? Resolve(string root, string relativePath, bool createParents)
    {
        if (!CheckpointPathRules.IsSafeRelativePath(relativePath) || CheckpointPathRules.IsProtected(relativePath))
        {
            throw new IOException($"Refusing to touch '{relativePath}': unsafe or protected path.");
        }

        var parts = relativePath.Split('/');
        var current = root;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            current = Path.Combine(current, parts[i]);
            if (RestorePlanner.IsLink(current))
            {
                throw new IOException($"Refusing to touch '{relativePath}': '{parts[i]}' is a symbolic link.");
            }
            if (File.Exists(current))
            {
                throw new IOException($"Cannot restore '{relativePath}': '{parts[i]}' is a file.");
            }
            if (!Directory.Exists(current))
            {
                if (!createParents) return null;
                Directory.CreateDirectory(current);
            }
        }

        var full = Path.Combine(current, parts[^1]);
        var realParent = WorkspacePathGuard.ResolveRealPath(current);
        if (realParent is null || !WorkspacePathGuard.IsInside(root, realParent))
        {
            throw new IOException($"Refusing to touch '{relativePath}': it resolves outside the workspace root.");
        }
        return full;
    }

    /// <summary>Deletes a file or a link itself (never what a link points to). A real folder is an error.</summary>
    private static void RemoveEntry(string full)
    {
        if (RestorePlanner.IsLink(full))
        {
            if (Directory.Exists(full) && OperatingSystem.IsWindows()) Directory.Delete(full, recursive: false);
            else File.Delete(full);
        }
        else if (File.Exists(full))
        {
            File.SetAttributes(full, FileAttributes.Normal);
            File.Delete(full);
        }
        else if (Directory.Exists(full))
        {
            throw new IOException($"Cannot replace '{full}': it is a folder that still has content.");
        }
    }

    private static void RemoveEmptyParents(string root, string full)
    {
        var directory = Path.GetDirectoryName(full);
        while (directory is not null && directory.Length > root.Length && WorkspacePathGuard.IsInside(root, directory))
        {
            if (RestorePlanner.IsLink(directory) || Directory.EnumerateFileSystemEntries(directory).Any()) return;
            Directory.Delete(directory, recursive: false);
            directory = Path.GetDirectoryName(directory);
        }
    }

    /// <summary>Removes a folder that holds nothing but empty folders; anything else is left for <see cref="RemoveEntry"/> to report.</summary>
    private static void RemoveEmptyTree(string directory)
    {
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (!RestorePlanner.IsLink(child)) RemoveEmptyTree(child);
        }
        if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory, recursive: false);
    }
}
