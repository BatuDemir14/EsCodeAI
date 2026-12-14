namespace EsCode.Application.Models;

/// <summary>Outcome of an attempt to summarise the oldest messages of a chat session.</summary>
public enum ChatCompactionStatus
{
    /// <summary>A summary was stored and the messages it covers were marked as compacted.</summary>
    Compacted,

    /// <summary>The session has too few old messages to summarise.</summary>
    NothingToCompact,

    /// <summary>The summary call failed or timed out; nothing was changed.</summary>
    Failed,

    SessionNotFound,

    /// <summary>Another compaction of the same session is still running.</summary>
    Busy
}
