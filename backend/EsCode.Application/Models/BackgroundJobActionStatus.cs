namespace EsCode.Application.Models;

public enum BackgroundJobActionStatus
{
    Ok,
    NotFound,

    /// <summary>The job is not in a state that allows the action (still running, already decided, nothing to apply).</summary>
    InvalidState,

    /// <summary>Refused for a reason the user can fix (uncommitted changes, not a Git repository, a turn running on the folder).</summary>
    Refused,

    /// <summary>The merge conflicted and was aborted; the user's repository is unchanged.</summary>
    MergeConflict
}
