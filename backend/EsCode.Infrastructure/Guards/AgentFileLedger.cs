using System.Collections.Concurrent;

namespace EsCode.Infrastructure.Guards;

/// <summary>
/// The files the agent CREATED in the current turn (issue #52), keyed by real path. <c>write_file</c> may overwrite
/// such a file and edits of it skip the content rules, because nothing the user had is at stake. It cannot be used to
/// reach a pre-existing file: a path is only recorded when nothing existed at its real path before the agent's write,
/// and it only counts while the file on disk still holds exactly what the agent last wrote (same SHA-256), so a file
/// the user (or a command) changed or replaced in between is treated as existing again. Entries never outlive their
/// turn: a new turn id starts empty, and only the most recent turns are kept.
/// </summary>
public sealed class AgentFileLedger
{
    private const int MaxTurns = 32;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _turns = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _order = new();

    public void Record(string? turnId, string realPath, string sha256)
    {
        if (string.IsNullOrEmpty(turnId)) return;
        var files = _turns.GetOrAdd(turnId, id =>
        {
            _order.Enqueue(id);
            return new ConcurrentDictionary<string, string>(PathComparer);
        });
        files[realPath] = sha256;
        while (_order.Count > MaxTurns && _order.TryDequeue(out var oldest)) _turns.TryRemove(oldest, out _);
    }

    public bool IsOwnNewFile(string? turnId, string realPath, string currentSha256) =>
        !string.IsNullOrEmpty(turnId) &&
        _turns.TryGetValue(turnId, out var files) &&
        files.TryGetValue(realPath, out var sha) &&
        string.Equals(sha, currentSha256, StringComparison.OrdinalIgnoreCase);
}
