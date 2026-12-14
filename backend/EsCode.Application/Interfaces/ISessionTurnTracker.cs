namespace EsCode.Application.Interfaces;

/// <summary>
/// The single registry of work that owns a session or workspace folders: running agent turns and running
/// checkpoint restores. Checking for a conflict and registering happen in one atomic step, so a turn and a
/// restore can never run on the same folder at the same time. Folders are compared by their real path
/// (symbolic links resolved), because two sessions on the same folder share its files.
/// </summary>
public interface ISessionTurnTracker
{
    /// <summary>
    /// Registers a turn until the returned scope is disposed, or returns null when a restore is running on the
    /// session or on any of the folders. Turns do not exclude each other.
    /// </summary>
    IDisposable? TryBeginTurn(string sessionId, IEnumerable<string> rootPaths);

    /// <summary>
    /// Registers a restore until the returned scope is disposed, or returns null when a turn or another restore
    /// is running on the session or on any of the folders.
    /// </summary>
    IDisposable? TryBeginRestore(string sessionId, IEnumerable<string> rootPaths);
}
