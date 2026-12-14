namespace EsCode.Application.Models;

/// <summary>One project rule file that was found in a workspace root.</summary>
/// <param name="RootLabel">Directory name of the workspace root the file belongs to.</param>
/// <param name="RelativePath">Path relative to that root, with forward slashes.</param>
/// <param name="Tokens">Estimated tokens of the text that went into the system prompt (0 when omitted).</param>
/// <param name="Truncated">The file was cut to fit a size limit.</param>
/// <param name="Omitted">The file was found but left out because the token limit was already used up.</param>
public sealed record ProjectRuleFile(
    string RootLabel,
    string RelativePath,
    int Tokens,
    bool Truncated,
    bool Omitted);
