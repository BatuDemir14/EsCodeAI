namespace EsCode.Application.Services.Completion;

/// <summary>How much text an inline completion sends to the model and accepts back.</summary>
public static class InlineCompletionLimits
{
    /// <summary>Lines before the cursor sent to the model (the cursor line counts as one).</summary>
    public const int PrefixLines = 150;

    /// <summary>Lines after the cursor sent to the model.</summary>
    public const int SuffixLines = 50;

    /// <summary>Character cap on the prefix after the line cut (very long lines).</summary>
    public const int MaxPrefixChars = 16_000;

    /// <summary>Character cap on the suffix after the line cut.</summary>
    public const int MaxSuffixChars = 6_000;

    /// <summary>Other open tabs used as context, and the characters taken from each.</summary>
    public const int MaxSnippets = 3;
    public const int MaxSnippetChars = 1_500;

    /// <summary>Output token cap of the model call.</summary>
    public const int MaxOutputTokens = 256;

    /// <summary>Upper bounds of the returned suggestion.</summary>
    public const int MaxCompletionChars = 2_000;
    public const int MaxCompletionLines = 60;

    /// <summary>Files larger than this are never completed (the editor does not even ask).</summary>
    public const int MaxFileChars = 1_048_576;

    public const int MaxPathLength = 1_024;
}
