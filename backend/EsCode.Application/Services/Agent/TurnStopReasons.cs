namespace EsCode.Application.Services.Agent;

/// <summary>
/// Why a turn was stopped before the model finished on its own. The value travels in the
/// <c>StopReason</c> field of the <c>done</c> event so the UI can explain it; the matching Turkish
/// sentence is always part of the answer text as well.
/// </summary>
public static class TurnStopReasons
{
    /// <summary>The model round budget of the turn ran out.</summary>
    public const string RoundLimit = "round_limit";

    /// <summary>The tool-call budget of the turn ran out.</summary>
    public const string ToolCallLimit = "tool_call_limit";

    /// <summary>The same tool call (name + normalised arguments) came back again and again, also as A/B/A/B.</summary>
    public const string RepeatedToolCall = "repeated_tool_call";

    /// <summary>The same failing call produced the same error output repeatedly.</summary>
    public const string RepeatedFailure = "repeated_failure";

    /// <summary>Several tool calls in a row failed or were denied.</summary>
    public const string ToolFailures = "tool_failures";

    /// <summary>The model kept calling tools the active mode does not allow.</summary>
    public const string DeniedTools = "denied_tools";

    /// <summary>A file was rewritten back and forth, or over and over.</summary>
    public const string FileOscillation = "file_oscillation";

    /// <summary>Several rounds in a row produced nothing new.</summary>
    public const string NoProgress = "no_progress";

    /// <summary>An approved plan was narrated instead of executed.</summary>
    public const string PlanNotExecuted = "plan_not_executed";

    /// <summary>A background job used up its token budget.</summary>
    public const string TokenBudget = "token_budget";

    /// <summary>The model returned no text at all.</summary>
    public const string EmptyResponse = "empty_response";
}
