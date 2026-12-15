namespace EsCode.Application.Models;

/// <summary>The project rule files of a workspace and the system-prompt section built from them.</summary>
/// <param name="PromptSection">Empty when no rule file was loaded.</param>
/// <param name="Truncated">At least one file was cut or omitted to stay inside the token limit.</param>
public sealed record ProjectRules(
    string PromptSection,
    IReadOnlyList<ProjectRuleFile> Files,
    bool Truncated)
{
    public static ProjectRules Empty { get; } = new(string.Empty, Array.Empty<ProjectRuleFile>(), false);
}
