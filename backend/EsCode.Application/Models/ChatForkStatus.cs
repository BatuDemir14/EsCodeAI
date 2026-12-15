namespace EsCode.Application.Models;

/// <summary>Outcome of forking a chat session from one of its user messages (issue #60).</summary>
public enum ChatForkStatus
{
    /// <summary>A new session was stored; the original is unchanged.</summary>
    Forked,

    SessionNotFound,

    /// <summary>The message does not exist in the session or is not a user message.</summary>
    MessageNotFound
}
