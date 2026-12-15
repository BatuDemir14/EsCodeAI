using System.Collections.Concurrent;

namespace EsCode.Application.Services.Permissions;

/// <summary>
/// The canonical full paths (symlinks resolved, as the write tool resolved them) of every file the agent created or
/// changed in a turn (issue #55). Recorded by the write guard at write time, so Auto mode's rules judge the file that
/// was really written, not the model's spelling of it. Only the most recent turns are kept.
/// </summary>
public sealed class TurnWrittenFiles
{
    private const int MaxTurns = 32;

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _turns = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _order = new();

    public void Record(string? turnId, string canonicalPath)
    {
        if (string.IsNullOrEmpty(turnId) || string.IsNullOrEmpty(canonicalPath)) return;
        var files = _turns.GetOrAdd(turnId, id =>
        {
            _order.Enqueue(id);
            return new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        });
        files[canonicalPath] = 0;
        while (_order.Count > MaxTurns && _order.TryDequeue(out var oldest)) _turns.TryRemove(oldest, out _);
    }

    public IReadOnlyList<string> For(string? turnId) =>
        !string.IsNullOrEmpty(turnId) && _turns.TryGetValue(turnId, out var files) ? [.. files.Keys] : [];
}
