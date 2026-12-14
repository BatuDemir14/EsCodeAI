namespace EsCode.Application.Models;

/// <summary>Outcome codes of an inline completion request.</summary>
public static class InlineCompletionStatus
{
    /// <summary>The model answered; the completion may still be empty after cleaning.</summary>
    public const string Ok = "ok";

    /// <summary>Inline completion is switched off in the settings; nothing was sent.</summary>
    public const string Disabled = "disabled";

    /// <summary>The file must not leave the machine (secret/credential name, ignored folder, binary content).</summary>
    public const string Skipped = "skipped";

    /// <summary>A recent provider failure is still being backed off from; nothing was sent.</summary>
    public const string BackingOff = "backoff";

    /// <summary>The model did not answer within the time limit.</summary>
    public const string Timeout = "timeout";

    /// <summary>The provider call failed; the reason is in the server log only.</summary>
    public const string Error = "error";
}
