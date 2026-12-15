namespace EsCode.Application.Models;

/// <summary>Values of <see cref="Domain.Models.HookRunInfo.Outcome"/>.</summary>
public static class HookOutcomes
{
    /// <summary>Exit code 0.</summary>
    public const string Ok = "ok";

    /// <summary>Exit code 2: the call was blocked, the prompt stopped, or the turn sent back (Stop).</summary>
    public const string Blocked = "blocked";

    /// <summary>Any other exit code: logged as a warning, the turn goes on.</summary>
    public const string Warning = "warning";

    /// <summary>The hook ran past its time limit and its process tree was killed.</summary>
    public const string Timeout = "timeout";

    /// <summary>The hook could not be started (missing program, denied command, invalid working directory).</summary>
    public const string Error = "error";
}
