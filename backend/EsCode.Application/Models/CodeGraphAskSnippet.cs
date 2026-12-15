namespace EsCode.Application.Models;

/// <summary>Source lines sent to the model for one graph file: <paramref name="StartLine"/> to <paramref name="EndLine"/>, redacted.</summary>
public sealed record CodeGraphAskSnippet(string NodeId, string Path, int StartLine, int EndLine, string Text);
