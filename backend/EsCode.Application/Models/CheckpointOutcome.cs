namespace EsCode.Application.Models;

/// <summary>How a checkpoint request ended.</summary>
public enum CheckpointOutcome
{
    Ok,

    /// <summary>Unknown session or checkpoint, a checkpoint of another session or workspace, or its snapshot data is gone.</summary>
    NotFound,

    /// <summary>An agent turn or another restore is running on the session or on one of its folders.</summary>
    Busy,

    /// <summary>Checkpoints cannot be used on this machine (Git is not installed) or for this workspace.</summary>
    Unavailable,

    /// <summary>The restore failed midway and every change it had made was undone; the workspace is as before.</summary>
    RolledBack,

    /// <summary>The restore failed midway and could not be undone automatically; the pre-restore checkpoint holds the previous state.</summary>
    PartiallyRestored,

    /// <summary>The restore could not start (snapshot or Git failure); nothing was changed.</summary>
    Failed
}
