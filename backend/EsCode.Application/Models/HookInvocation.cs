using EsCode.Domain.Entities;

namespace EsCode.Application.Models;

/// <summary>Everything a hook event is about: what is passed to the hook on stdin and in its environment.</summary>
/// <param name="ToolInputJson">The tool arguments as the model sent them (already validated as a JSON object).</param>
/// <param name="ToolResult">Text result of the tool (PostToolUse).</param>
/// <param name="Prompt">The prompt as typed (UserPromptSubmit).</param>
/// <param name="ExpandedPrompt">The prompt as the model receives it, when a slash command expanded it.</param>
/// <param name="IsReadOnlyMode">True when the mode cannot write files; workspace hooks are not run then.</param>
public sealed record HookInvocation(
    string Event,
    Workspace Workspace,
    AppSettings Settings,
    string? SessionId,
    bool IsReadOnlyMode,
    string? ToolName = null,
    string? ToolInputJson = null,
    string? ToolResult = null,
    string? Prompt = null,
    string? ExpandedPrompt = null,
    IReadOnlyList<string>? FilePaths = null);
