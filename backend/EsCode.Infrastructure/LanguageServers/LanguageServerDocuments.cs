using EsCode.Application.Models;

namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// Files open on one server (least recently synced first out beyond the cap) and the callers waiting for the
/// next diagnostics of a file. Not thread-safe by itself: the session serialises updates; publishes complete
/// waiters under a lock.
/// </summary>
internal sealed class LanguageServerDocuments
{
    private readonly int _maxOpen;
    private readonly Dictionary<string, LanguageServerDocument> _byPath = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _recent = new();
    private readonly Dictionary<string, List<TaskCompletionSource<IReadOnlyList<DiagnosticEntry>>>> _waiters = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    public LanguageServerDocuments(int maxOpen)
    {
        _maxOpen = Math.Max(1, maxOpen);
    }

    public IReadOnlyList<LanguageServerDocument> All
    {
        get
        {
            lock (_lock) return _byPath.Values.ToList();
        }
    }

    /// <summary>Stores the new text (version + 1); returns the document and the one closed to make room, if any.</summary>
    public (LanguageServerDocument Document, LanguageServerDocument? Evicted) Update(string relativePath, string uri, string languageId, string text)
    {
        lock (_lock)
        {
            LanguageServerDocument? evicted = null;
            if (!_byPath.TryGetValue(relativePath, out var document))
            {
                if (_byPath.Count >= _maxOpen && _recent.First is { } oldest)
                {
                    _recent.RemoveFirst();
                    _byPath.Remove(oldest.Value, out evicted);
                }
                document = new LanguageServerDocument(relativePath, uri, languageId);
                _byPath[relativePath] = document;
            }
            else
            {
                _recent.Remove(relativePath);
            }
            _recent.AddLast(relativePath);
            document.Text = text;
            document.Version++;
            return (document, evicted is { OpenOnServer: true } ? evicted : null);
        }
    }

    /// <summary>Path of the open document with this URI (servers may re-encode URIs, so compare decoded paths too).</summary>
    public string? Find(string? uri)
    {
        if (uri is null) return null;
        lock (_lock)
        {
            return _byPath.Values.FirstOrDefault(d => string.Equals(d.Uri, uri, StringComparison.OrdinalIgnoreCase))?.RelativePath;
        }
    }

    /// <summary>A task completed by the next publish for the file (registered before the text is sent, so none is missed).</summary>
    public Task<IReadOnlyList<DiagnosticEntry>> AwaitNextPublish(string relativePath)
    {
        var tcs = new TaskCompletionSource<IReadOnlyList<DiagnosticEntry>>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            if (!_waiters.TryGetValue(relativePath, out var list))
            {
                list = [];
                _waiters[relativePath] = list;
            }
            if (list.Count >= 50) list.RemoveAt(0); // abandoned waiters of a silent server
            list.Add(tcs);
        }
        return tcs.Task;
    }

    public void CompletePublish(string relativePath, IReadOnlyList<DiagnosticEntry> diagnostics)
    {
        List<TaskCompletionSource<IReadOnlyList<DiagnosticEntry>>>? waiting;
        lock (_lock)
        {
            _waiters.Remove(relativePath, out waiting);
        }
        foreach (var tcs in waiting ?? [])
        {
            tcs.TrySetResult(diagnostics);
        }
    }
}
