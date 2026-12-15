namespace EsCode.Application.Models;

/// <summary>The points in a turn where user-defined hooks run (issue #16).</summary>
public static class HookEvents
{
    /// <summary>Before a tool call runs; exit code 2 blocks the call.</summary>
    public const string PreToolUse = "PreToolUse";

    /// <summary>After a tool call ran successfully; output is appended to the tool result as untrusted text.</summary>
    public const string PostToolUse = "PostToolUse";

    /// <summary>When the user's prompt arrives, before the model is called; exit code 2 stops the turn.</summary>
    public const string UserPromptSubmit = "UserPromptSubmit";

    /// <summary>When the model has finished the turn; exit code 2 sends stderr back and the turn continues (at most 3 times).</summary>
    public const string Stop = "Stop";

    public static IReadOnlyList<string> All { get; } = [PreToolUse, PostToolUse, UserPromptSubmit, Stop];

    /// <summary>True for the events whose matcher is applied to a tool name.</summary>
    public static bool IsToolEvent(string hookEvent) => hookEvent is PreToolUse or PostToolUse;
}
