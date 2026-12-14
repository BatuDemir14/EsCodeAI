namespace EsCode.Infrastructure.Mcp;

/// <summary>The last stderr lines of a server (thread-safe ring buffer); known secret values are blanked out.</summary>
internal sealed class McpLogBuffer
{
    private const int MaxLineChars = 2_000;

    private readonly int _capacity;
    private readonly Queue<string> _lines = new();
    private readonly object _sync = new();
    private string[] _secrets = [];

    public McpLogBuffer(int capacity)
    {
        _capacity = Math.Max(1, capacity);
    }

    public void SetSecrets(IEnumerable<string> secrets)
    {
        lock (_sync) _secrets = secrets.Distinct().ToArray();
    }

    public void Add(string line)
    {
        if (line.Length > MaxLineChars) line = line[..MaxLineChars] + " …";
        lock (_sync)
        {
            foreach (var secret in _secrets)
            {
                line = line.Replace(secret, "***", StringComparison.Ordinal);
            }
            _lines.Enqueue(line);
            while (_lines.Count > _capacity) _lines.Dequeue();
        }
    }

    public IReadOnlyList<string> Snapshot()
    {
        lock (_sync) return _lines.ToArray();
    }
}
