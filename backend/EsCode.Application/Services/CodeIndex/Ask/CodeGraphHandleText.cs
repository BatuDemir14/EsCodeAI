using System.Text.RegularExpressions;

namespace EsCode.Application.Services.CodeIndex.Ask;

/// <summary>
/// Replaces the short file handles of the prompt (<c>N30</c>, <c>`N30`</c>, <c>[N30]</c>) in a model's text with
/// the file's path in backticks, so the answer reads with real file names and the desktop can turn them into
/// links. Handles that are not in the context are left as they are.
/// </summary>
public static partial class CodeGraphHandleText
{
    public static string Replace(string text, IReadOnlyDictionary<string, string> handles, CodeGraphReferenceResolver resolver)
    {
        if (string.IsNullOrEmpty(text) || handles.Count == 0) return text;
        return Handle().Replace(text, m =>
        {
            var handle = m.Groups["handle"].Value;
            return handles.TryGetValue(handle, out var id) && resolver.Find(id) is { } node ? $"`{node.Path}`" : m.Value;
        });
    }

    [GeneratedRegex(@"`?\[?\b(?<handle>N\d{1,3})\b\]?`?", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Handle();
}
