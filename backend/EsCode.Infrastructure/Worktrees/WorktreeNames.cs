using System.Security.Cryptography;
using System.Text;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>Names of our worktree folders and branches: <c>&lt;data&gt;/worktrees/&lt;repo-hash&gt;/&lt;job-id&gt;</c>, <c>escode/&lt;slug&gt;-&lt;job-id-8&gt;</c>.</summary>
public static class WorktreeNames
{
    public const string BranchPrefix = "escode/";

    /// <summary>First 16 hex characters of the SHA-256 of the repository's real top folder.</summary>
    public static string RepositoryHash(string repositoryRoot)
    {
        var normalized = Path.TrimEndingDirectorySeparator(repositoryRoot);
        if (!OperatingSystem.IsLinux()) normalized = normalized.ToLowerInvariant();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16];
    }

    /// <summary>A branch name of ours for the job; <paramref name="extraIdCharacters"/> lengthens the id part after a collision.</summary>
    public static string Branch(string shortName, string jobId, int extraIdCharacters = 0)
    {
        var idPart = jobId.Length <= 8 + extraIdCharacters ? jobId : jobId[..(8 + extraIdCharacters)];
        return $"{BranchPrefix}{Slug(shortName)}-{idPart}";
    }

    public static bool IsOurs(string? branchName) =>
        branchName is not null && branchName.StartsWith(BranchPrefix, StringComparison.Ordinal) && branchName.Length > BranchPrefix.Length;

    /// <summary>Lower-case ASCII letters and digits joined by single dashes, at most 24 characters; <c>is</c> when nothing is left.</summary>
    public static string Slug(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in (text ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            var lower = char.ToLowerInvariant(c);
            if (lower is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                builder.Append(lower);
            }
            else if (lower == 'ı')
            {
                builder.Append('i');
            }
            else if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark &&
                     builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
            if (builder.Length >= 24) break;
        }
        var slug = builder.ToString().Trim('-');
        return slug.Length == 0 ? "is" : slug;
    }
}
