using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IContextEngine
{
    Task<(string EnrichedContextBlock, List<string> ResolvedRefs)> BuildContextAsync(
        string workspaceRoot,
        string userPrompt,
        string? activeFilePath,
        string? activeFileContent,
        string? selectedCode,
        List<string>? attachedFiles,
        int maxContextTokens = 12000,
        CancellationToken ct = default);
    int EstimateTokens(string text);
    string TruncateToTokenBudget(string text, int maxTokens);
}
