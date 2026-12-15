using EsCode.Application.Models.Observability;

namespace EsCode.Application.Interfaces;

/// <summary>Local storage of turn traces (SQLite). Nothing here leaves the computer.</summary>
public interface ITurnTraceRepository
{
    /// <summary>Stores a trace (replacing one with the same id) and, when given, the full request texts of its calls.</summary>
    Task SaveAsync(TurnTraceRecord trace, IReadOnlyList<TraceRequestText> requestTexts, CancellationToken ct = default);

    /// <summary>The trace of the turn that produced this assistant message, or of the turn this user message started.</summary>
    Task<TurnTraceRecord?> GetByMessageAsync(string messageId, CancellationToken ct = default);

    /// <summary>All traces of a session, oldest first.</summary>
    Task<List<TurnTraceRecord>> GetBySessionAsync(string sessionId, CancellationToken ct = default);

    Task<List<TraceRequestText>> GetRequestTextsAsync(string traceId, CancellationToken ct = default);

    Task DeleteForSessionAsync(string sessionId, CancellationToken ct = default);

    /// <summary>
    /// Removes traces older than <paramref name="retentionDays"/>, then the oldest ones until all traces together
    /// take at most <paramref name="maxBytes"/>. Returns how many traces were removed.
    /// </summary>
    Task<int> PruneAsync(int retentionDays, long maxBytes, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>Bytes the stored traces (and request texts) take.</summary>
    Task<long> GetStoredBytesAsync(CancellationToken ct = default);
}
