namespace EsCode.Application.Services.Guards;

/// <summary>How a terminal command is handled (issue #52). Only <see cref="Safe"/> and <see cref="EntryPoint"/> can ever skip a prompt.</summary>
public enum CommandSafety
{
    /// <summary>Provably harmless (see <see cref="StrictSafeCommands"/>): runs without asking under every policy.</summary>
    Safe = 0,

    /// <summary>A known build/test entry point in its exact form: runs without asking under <c>auto_build</c>/<c>auto_all</c>.</summary>
    EntryPoint = 1,

    /// <summary>Not provably safe: the normal terminal approval, which asks under every policy (<c>auto_all</c> included).</summary>
    NeedsApproval = 2,

    /// <summary>Recognised as deleting, moving or overwriting files (or an unbounded UPDATE): always asked, one-time only; refused in read-only modes.</summary>
    Destructive = 3,

    /// <summary>A destructive database command: never run (unless <c>AllowDestructiveSql</c>, then <see cref="Destructive"/>).</summary>
    Forbidden = 4
}
