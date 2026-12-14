namespace EsCode.Application.Models;

/// <summary>
/// A job's worktree can no longer be used safely: its <c>.git</c> pointer was changed (<see cref="Tampered"/>), or its
/// <c>.gitattributes</c> name filter, diff or merge drivers the user's configuration does not define. Nothing was
/// committed; the message names the file and line.
/// </summary>
public sealed class WorktreeSafetyException : InvalidOperationException
{
    public const string TamperedStopReason = "tampered";
    public const string UnsafeAttributesStopReason = "unsafe_attributes";

    public WorktreeSafetyException(string message, bool tampered)
        : base(message)
    {
        Tampered = tampered;
    }

    public bool Tampered { get; }

    public string StopReason => Tampered ? TamperedStopReason : UnsafeAttributesStopReason;
}
