namespace EsCode.Application.Models.Observability;

/// <summary>Who denied a tool call (<see cref="ToolCallTrace.DecidedBy"/>).</summary>
public static class ToolDecisionSources
{
    /// <summary>The tool name is not known to the broker.</summary>
    public const string UnknownTool = "unknown_tool";

    /// <summary>The active mode or a setting does not grant the tool's permission.</summary>
    public const string ModePolicy = "mode_policy";

    /// <summary>The arguments were not a valid JSON object.</summary>
    public const string InvalidArguments = "invalid_arguments";

    /// <summary>The approved-plan write guard (no new plan files while a plan runs).</summary>
    public const string PlanGuard = "plan_guard";

    /// <summary>A PreToolUse hook blocked the call.</summary>
    public const string Hook = "hook";

    /// <summary>The command matched the command denylist.</summary>
    public const string CommandDenylist = "command_denylist";

    /// <summary>The user rejected the terminal command.</summary>
    public const string UserTerminal = "user_terminal";

    /// <summary>The user rejected (or could not approve) an MCP tool.</summary>
    public const string UserMcp = "user_mcp";

    /// <summary>The web fetch approval or address guard refused the host.</summary>
    public const string WebApproval = "web_approval";

    /// <summary>A guard of the tool itself refused the call (path, workspace or edit guards).</summary>
    public const string ToolGuard = "tool_guard";
}
