namespace EsCode.Application.Models.Observability;

/// <summary>Keys of <see cref="ContextComponent"/>; the app shows each with its own Turkish label.</summary>
public static class ContextComponentKeys
{
    /// <summary>Mode instructions, workspace header and enabled coding rules (stable system prompt).</summary>
    public const string SystemPrompt = "system_prompt";

    /// <summary>AGENTS.md / CLAUDE.md style rule files of the open roots.</summary>
    public const string ProjectRules = "project_rules";

    /// <summary>The code index map in the system prompt.</summary>
    public const string CodeMap = "code_map";

    /// <summary>System prompt text that belongs to this turn only (invoked skills, roots list, approved plan).</summary>
    public const string SystemPerTurn = "system_per_turn";

    /// <summary>JSON schemas of the tools the model may call.</summary>
    public const string ToolDefinitions = "tool_definitions";

    /// <summary>The stored summary that stands in for compacted messages.</summary>
    public const string Summary = "summary";

    /// <summary>Earlier messages of the conversation.</summary>
    public const string History = "history";

    /// <summary>Workspace context attached to the current message (active file, selection, attachments, session files).</summary>
    public const string WorkspaceContext = "workspace_context";

    /// <summary>The user's current message (and the to-do list that rides on it).</summary>
    public const string CurrentMessage = "current_message";

    /// <summary>Results of the tools that ran earlier in this turn.</summary>
    public const string ToolResults = "tool_results";

    /// <summary>The model's own earlier replies and tool calls of this turn, and notes the agent added.</summary>
    public const string TurnMessages = "turn_messages";
}
