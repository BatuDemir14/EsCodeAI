namespace EsCode.Infrastructure.Checkpoints;

/// <summary>
/// Paths the checkpoint store never snapshots, writes or deletes, whatever a project's <c>.gitignore</c> says
/// (a project can re-include <c>.env</c> with a negated pattern; this list still wins), and the check that a
/// path read from a snapshot stays inside its root.
/// </summary>
public static class CheckpointPathRules
{
    private static readonly string[] ExcludedDirectories =
        ["node_modules", "bin", "obj", "dist", ".git", ".ssh", ".aws", ".gnupg"];

    private static readonly string[] SecretExtensions =
        [".pem", ".key", ".pfx", ".p12", ".jks", ".keystore", ".ppk", ".kdbx"];

    private static readonly string[] SecretNames =
        [".npmrc", ".netrc", ".pypirc", ".git-credentials", "credentials", "credentials.json", "secrets.json"];

    private static readonly string[] SecretPrefixes = [".env", "id_rsa", "id_dsa", "id_ecdsa", "id_ed25519"];

    /// <summary>Patterns for the shadow repository's <c>info/exclude</c>, so Git does not even walk these folders.</summary>
    public static string ExcludeFileContent
    {
        get
        {
            var lines = new List<string> { "# Written by EsCode; never snapshotted." };
            lines.AddRange(ExcludedDirectories.Select(d => d + "/"));
            lines.AddRange(SecretExtensions.Select(e => "*" + e));
            lines.AddRange(SecretNames);
            lines.AddRange(SecretPrefixes.Select(p => p + "*"));
            return string.Join('\n', lines) + "\n";
        }
    }

    /// <summary>True for a path below an excluded folder or naming a secret/credential file.</summary>
    public static bool IsProtected(string relativePath)
    {
        var parts = relativePath.Split('/');
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (ExcludedDirectories.Contains(parts[i], StringComparer.OrdinalIgnoreCase)) return true;
        }

        var name = parts[^1];
        if (string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase)) return true;
        if (SecretNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
        if (SecretPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return true;
        return SecretExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// True when the path (as Git stores it: relative, forward slashes) can only name something below the root:
    /// no empty, <c>.</c> or <c>..</c> segment, no <c>.git</c> segment, not rooted, and on Windows no backslash or colon.
    /// </summary>
    public static bool IsSafeRelativePath(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath) || relativePath.Contains('\0')) return false;
        if (relativePath[0] == '/' || Path.IsPathRooted(relativePath)) return false;
        if (OperatingSystem.IsWindows() && (relativePath.Contains('\\') || relativePath.Contains(':'))) return false;

        foreach (var part in relativePath.Split('/'))
        {
            if (part.Length == 0 || part == "." || part == "..") return false;
            if (string.Equals(part.TrimEnd(' ', '.'), ".git", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
}
