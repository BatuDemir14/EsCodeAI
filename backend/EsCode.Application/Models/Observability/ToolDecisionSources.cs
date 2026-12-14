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

    /// <summary>write_file/batch_write_files refused to overwrite an existing file (issue #52).</summary>
    public const string ExistingFile = "existing_file_guard";

    /// <summary>A change touching protected content was declined or could not be approved (issue #52).</summary>
    public const string EditScope = "edit_scope_guard";

    /// <summary>A write into git internals (.git, a git directory layout) was refused (issue #52).</summary>
    public const string GitInternals = "git_internals_guard";

    /// <summary>A destructive terminal command was declined, or refused in a read-only mode (issue #52).</summary>
    public const string DestructiveCommand = "destructive_command_guard";

    /// <summary>A destructive database command was refused by the database safety rule (issue #52).</summary>
    public const string DatabaseForbidden = "database_guard";

    /// <summary>A guard of the tool itself refused the call (path, workspace or edit guards).</summary>
    public const string ToolGuard = "tool_guard";
}
