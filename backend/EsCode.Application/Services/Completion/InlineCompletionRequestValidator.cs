using EsCode.Application.Models;

namespace EsCode.Application.Services.Completion;

/// <summary>Rejects malformed completion requests before any work is done.</summary>
public static class InlineCompletionRequestValidator
{
    /// <returns>An error message, or null when the request is acceptable.</returns>
    public static string? Validate(InlineCompletionRequest? request)
    {
        if (request is null) return "Request body is required.";
        if (string.IsNullOrWhiteSpace(request.FilePath)) return "filePath is required.";
        if (request.FilePath.Length > InlineCompletionLimits.MaxPathLength) return "filePath is too long.";
        if (request.Prefix is null || request.Suffix is null) return "prefix and suffix are required.";
        if ((long)request.Prefix.Length + request.Suffix.Length > InlineCompletionLimits.MaxFileChars)
        {
            return "The text around the cursor is larger than 1 MB.";
        }

        if (request.OpenTabSnippets is { Count: > 20 }) return "Too many openTabSnippets.";
        if (request.OpenTabSnippets?.Any(s => s is null || s.FilePath is null || s.Content is null) == true)
        {
            return "Each openTabSnippet needs filePath and content.";
        }

        return null;
    }
}
