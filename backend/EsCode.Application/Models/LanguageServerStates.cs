namespace EsCode.Application.Models;

/// <summary>States of <see cref="LanguageServerStatusInfo"/>.</summary>
public static class LanguageServerStates
{
    /// <summary>The server executable was not found; the feature is off for that language.</summary>
    public const string NotInstalled = "not_installed";

    /// <summary>Starting the server would run project code the approval policy has not allowed yet.</summary>
    public const string ApprovalRequired = "approval_required";

    /// <summary>Allowed and installed, not started yet (it starts with the first file of its language).</summary>
    public const string Idle = "idle";

    public const string Starting = "starting";
    public const string Running = "running";

    /// <summary>Stopped (idle timeout or on request); starts again on the next file.</summary>
    public const string Stopped = "stopped";

    /// <summary>Crashed again after its one restart, or could not start.</summary>
    public const string Failed = "failed";
}
