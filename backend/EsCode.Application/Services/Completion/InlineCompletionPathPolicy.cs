namespace EsCode.Application.Services.Completion;

/// <summary>
/// Files whose text never leaves the machine for a completion: secret and credential files (by name), files below
/// an ignored or build folder, and text that looks binary. The desktop's <c>isBlockedPath</c> applies the same
/// rules; a shared case table (<c>inline-completion-path-cases.json</c>) keeps the two in agreement.
/// </summary>
/// <remarks>
/// Fail closed: every path segment is checked, and so is every ':'-separated piece of a segment. That covers the
/// editor's multi-root names ("root:path"), Windows drive letters ("C:"), NTFS alternate data streams
/// (".env:stream") and file names that simply contain ':' ("x:.env") without having to decide which ':' is which.
/// The price is that a piece that only looks like a secret or an excluded folder also blocks the file.
/// Paths that cannot be read (empty, control characters, no file name) are blocked.
/// </remarks>
public static class InlineCompletionPathPolicy
{
    private static readonly string[] AlwaysExcludedDirectories =
        [".git", "node_modules", "bin", "obj", "dist", ".ssh", ".aws", ".gnupg", ".escode"];

    private static readonly string[] SecretExtensions =
        [".pem", ".key", ".pfx", ".p12", ".jks", ".keystore", ".ppk", ".kdbx", ".crt", ".cer"];

    private static readonly string[] SecretNames =
        [".npmrc", ".netrc", ".pypirc", ".git-credentials", "credentials", "credentials.json", "secrets.json",
         ".htpasswd", "known_hosts", "authorized_keys"];

    private static readonly string[] SecretPrefixes = [".env", "id_rsa", "id_dsa", "id_ecdsa", "id_ed25519"];

    /// <summary>True when the file at <paramref name="filePath"/> must not be sent to the model.</summary>
    public static bool IsBlocked(string filePath, IReadOnlyCollection<string>? ignoredDirectories = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || filePath.Any(char.IsControl)) return true;

        var segments = filePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return true;

        for (int i = 0; i < segments.Length; i++)
        {
            bool isFileName = i == segments.Length - 1;
            foreach (var piece in Pieces(segments[i]))
            {
                if (IsSecretName(piece)) return true;
                if (!isFileName && IsExcludedDirectory(piece, ignoredDirectories)) return true;
            }
        }

        return Pieces(segments[^1]).All(p => p.Length == 0);
    }

    /// <summary>True for text with a NUL character, which source files do not contain.</summary>
    public static bool LooksBinary(string text) => text.Contains('\0');

    /// <summary>The segment itself plus each of its ':'-separated parts, trailing dots and spaces removed (Windows ignores them).</summary>
    private static IEnumerable<string> Pieces(string segment)
    {
        yield return Clean(segment);
        if (!segment.Contains(':')) yield break;
        foreach (var part in segment.Split(':'))
        {
            yield return Clean(part);
        }
    }

    private static string Clean(string name) => name.Trim().TrimEnd('.', ' ');

    private static bool IsSecretName(string name)
    {
        if (name.Length == 0) return false;
        if (SecretNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
        if (SecretPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return true;
        return SecretExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsExcludedDirectory(string name, IReadOnlyCollection<string>? ignoredDirectories) =>
        AlwaysExcludedDirectories.Contains(name, StringComparer.OrdinalIgnoreCase) ||
        (ignoredDirectories is not null && ignoredDirectories.Contains(name, StringComparer.OrdinalIgnoreCase));
}
