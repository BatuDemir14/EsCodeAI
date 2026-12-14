namespace EsCode.Application.Interfaces;

/// <summary>Knows which sessions and workspace folders have an agent turn running, so a restore can be refused meanwhile.</summary>
public interface ISessionTurnTracker
{
    /// <summary>Marks a turn as running until the returned scope is disposed.</summary>
    IDisposable Begin(string sessionId, IEnumerable<string> rootPaths);

    /// <summary>True while a turn runs on the session or on any of the folders.</summary>
    bool IsRunning(string sessionId, IEnumerable<string> rootPaths);
}
