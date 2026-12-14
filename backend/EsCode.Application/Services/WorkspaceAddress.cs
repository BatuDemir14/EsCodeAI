using EsCode.Application.Models;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services;

/// <summary>
/// Parses and validates file addresses of a workspace. An address is <c>rootName:relative/path</c>;
/// the prefix is optional when the workspace has a single root. Every result is guaranteed to stay
/// inside the root it names.
/// </summary>
public static class WorkspaceAddress
{
    /// <summary>
    /// Splits <c>root:path</c>. Returns false when the text has no root prefix: no colon, a colon after a
    /// path separator, or a Windows drive path such as <c>C:\src</c> / <c>C:/src</c>.
    /// </summary>
    public static bool TrySplit(string? address, out string rootName, out string path)
    {
        rootName = string.Empty;
        path = address?.Trim() ?? string.Empty;

        var colon = path.IndexOf(':');
        if (colon <= 0) return false;

        var prefix = path[..colon];
        if (prefix.IndexOfAny(['/', '\\']) >= 0) return false;
        if (IsWindowsDrivePath(path)) return false;

        rootName = prefix.Trim();
        path = path[(colon + 1)..].Trim();
        return rootName.Length > 0;
    }

    /// <summary>True for <c>X:\…</c> and <c>X:/…</c>, whatever the current operating system is.</summary>
    public static bool IsWindowsDrivePath(string? path) =>
        path is { Length: >= 3 } && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\';

    /// <summary>
    /// Resolves an address against the roots of a workspace.
    /// </summary>
    /// <exception cref="InvalidOperationException">The workspace has no roots.</exception>
    /// <exception cref="ArgumentException">Unknown root name, or a relative path without a root in a multi-root workspace.</exception>
    /// <exception cref="UnauthorizedAccessException">The path leaves its root or is inside no root.</exception>
    public static WorkspaceFileLocation Resolve(Workspace workspace, string? address)
    {
        var roots = workspace.Roots;
        if (roots.Count == 0)
        {
            throw new InvalidOperationException("No active workspace folder selected.");
        }

        if (TrySplit(address, out var rootName, out var path))
        {
            var named = workspace.FindRootByName(rootName)
                ?? throw new ArgumentException(
                    $"Unknown workspace root '{rootName}' in '{address}'. Open roots: {DescribeRoots(workspace)}.");
            return ResolveInRoot(workspace, named, path);
        }

        if (IsWindowsDrivePath(path) && !Path.IsPathRooted(path))
        {
            // A drive path on a system without drives can never be inside a root.
            throw new UnauthorizedAccessException(
                $"Security Violation: Path '{address}' is not inside any workspace root ({DescribeRoots(workspace)}).");
        }

        if (Path.IsPathRooted(path))
        {
            // Longest root first, so a root nested inside another one wins for its own files.
            foreach (var root in roots.OrderByDescending(r => r.Path.Length))
            {
                if (TryResolveWithinRoot(root.Path, path, out var full))
                {
                    return ToLocation(workspace, root, full);
                }
            }

            throw new UnauthorizedAccessException(
                $"Security Violation: Path '{address}' is not inside any workspace root ({DescribeRoots(workspace)}).");
        }

        if (roots.Count == 1)
        {
            return ResolveInRoot(workspace, roots[0], path);
        }

        throw new ArgumentException(
            $"Ambiguous path '{address}': this workspace has several roots ({DescribeRoots(workspace)}). " +
            $"Prefix the path with a root name, e.g. '{roots[0].Name}:{(path is "" or "." ? "src/file.txt" : path)}'.");
    }

    /// <summary>Resolves a path that must belong to the given root.</summary>
    public static WorkspaceFileLocation ResolveInRoot(Workspace workspace, WorkspaceRoot root, string? path) =>
        ToLocation(workspace, root, ResolveWithinRoot(root.Path, path ?? string.Empty));

    /// <summary>
    /// Canonicalises a relative or absolute path and rejects it when it is outside <paramref name="rootPath"/>.
    /// </summary>
    public static string ResolveWithinRoot(string rootPath, string relativeOrFullPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            throw new InvalidOperationException("No active workspace folder selected.");
        }

        if (!TryResolveWithinRoot(rootPath, relativeOrFullPath, out var candidate))
        {
            throw new UnauthorizedAccessException(
                $"Security Violation: Path '{relativeOrFullPath}' escapes workspace boundary '{CanonicalRoot(rootPath)}'.");
        }

        return candidate;
    }

    private static bool TryResolveWithinRoot(string rootPath, string relativeOrFullPath, out string candidate)
    {
        var canonicalRoot = CanonicalRoot(rootPath);

        if (string.IsNullOrWhiteSpace(relativeOrFullPath) || relativeOrFullPath is "." or "/" or "\\")
        {
            candidate = canonicalRoot;
        }
        else if (Path.IsPathRooted(relativeOrFullPath))
        {
            candidate = Path.GetFullPath(relativeOrFullPath);
        }
        else
        {
            var normalizedRel = relativeOrFullPath.TrimStart('/', '\\');
            candidate = Path.GetFullPath(Path.Combine(canonicalRoot, normalizedRel));
        }

        var rootWithSep = canonicalRoot + Path.DirectorySeparatorChar;
        return string.Equals(candidate, canonicalRoot, StringComparison.OrdinalIgnoreCase) ||
               candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
    }

    private static string CanonicalRoot(string rootPath) =>
        Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static WorkspaceFileLocation ToLocation(Workspace workspace, WorkspaceRoot root, string fullPath)
    {
        var relative = Path.GetRelativePath(CanonicalRoot(root.Path), fullPath).Replace('\\', '/');
        if (relative == ".") relative = string.Empty;
        return new WorkspaceFileLocation(root, relative, fullPath, workspace.Id, workspace.Roots.Count > 1);
    }

    private static string DescribeRoots(Workspace workspace) =>
        string.Join(", ", workspace.Roots.Select(r => r.Name));
}
