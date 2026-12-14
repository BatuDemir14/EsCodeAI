using EsCode.Application.Models;

namespace EsCode.Api.Contracts;

/// <summary>Project rule files loaded for a workspace; file contents are not included.</summary>
public sealed record ProjectRulesDto(
    IReadOnlyList<ProjectRuleFile> Files,
    bool Truncated,
    int MaxTotalTokens);
