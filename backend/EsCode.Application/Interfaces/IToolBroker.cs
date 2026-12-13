using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface IToolBroker
{
    IReadOnlyList<LlmToolDefinition> GetPermittedTools(ModeProfile mode, AppSettings settings);
    bool IsToolConcurrencySafe(string toolName);
    Task<ToolExecutionRecord> ExecuteToolAsync(LlmToolCall call, ToolExecutionContext context, CancellationToken ct = default);
}
