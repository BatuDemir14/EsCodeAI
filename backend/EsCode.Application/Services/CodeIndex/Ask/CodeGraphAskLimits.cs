namespace EsCode.Application.Services.CodeIndex.Ask;

/// <summary>
/// Caps that keep a graph question inside a small local model's context window (about 8k tokens with the
/// answer): at most this many files, edges and characters of source go into the prompt.
/// </summary>
public static class CodeGraphAskLimits
{
    /// <summary>Files of the graph the backend asks for (the view's own graph may be larger).</summary>
    public const int GraphMaxNodes = 60;

    public const int MaxPromptNodes = 40;
    public const int MaxPromptEdges = 120;

    /// <summary>Files whose source is quoted: the starting points first, then their direct neighbours.</summary>
    public const int MaxSnippetFiles = 8;

    public const int SnippetLinesBefore = 3;
    public const int MaxSnippetLines = 40;
    public const int MaxSnippetChars = 2000;
    public const int MaxTotalSnippetChars = 12_000;
    public const int MaxLineChars = 240;

    public const int MaxQuestionChars = 2000;
    public const int MaxHistoryTurns = 4;
    public const int MaxHistoryChars = 1200;

    public const int MaxOutputTokens = 1200;

    /// <summary>The model's text is read up to this length; anything longer is cut.</summary>
    public const int MaxAnswerChars = 24_000;

    /// <summary>Raw text kept in the response.</summary>
    public const int MaxRawTextChars = 8000;

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(120);
}
