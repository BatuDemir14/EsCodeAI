namespace EsCode.Application.Services.Completion;

/// <summary>
/// Files whose text never leaves the machine for a completion: secret and credential files (by name), files below
/// an ignored or build folder, and text that looks binary. Mirrors the checkpoint store's secret list.
/// </summary>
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
        if (string.IsNullOrWhiteSpace(filePath)) return true;

        // ':' too: the editor names files of a multi-root workspace "root:path" (and Windows paths "C:\\...").
        var parts = filePath.Split(['/', '\\', ':'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return true;

        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (AlwaysExcludedDirectories.Contains(parts[i], StringComparer.OrdinalIgnoreCase)) return true;
            if (ignoredDirectories is not null && ignoredDirectories.Contains(parts[i], StringComparer.OrdinalIgnoreCase)) return true;
        }

        var name = parts[^1];
        if (SecretNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
        if (SecretPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return true;
        return SecretExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True for text with a NUL character, which source files do not contain.</summary>
    public static bool LooksBinary(string text) => text.Contains('\0');
}
