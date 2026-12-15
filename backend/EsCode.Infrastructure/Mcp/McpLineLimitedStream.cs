namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// Read-only wrapper over a server's stdout that fails once a single line (one JSON-RPC message) grows past the
/// limit, so a misbehaving server cannot make the client buffer unbounded data.
/// </summary>
internal sealed class McpLineLimitedStream : Stream
{
    private readonly Stream _inner;
    private readonly int _maxLineBytes;
    private long _currentLine;

    public McpLineLimitedStream(Stream inner, int maxLineBytes)
    {
        _inner = inner;
        _maxLineBytes = maxLineBytes;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Track(buffer.AsSpan(offset, _inner.Read(buffer, offset, count)));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await _inner.ReadAsync(buffer, cancellationToken);
        return Track(buffer.Span[..read]);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    private int Track(ReadOnlySpan<byte> data)
    {
        var firstNewline = data.IndexOf((byte)'\n');
        if (firstNewline < 0)
        {
            _currentLine += data.Length;
        }
        else
        {
            if (_currentLine + firstNewline > _maxLineBytes) Fail();
            _currentLine = data.Length - data.LastIndexOf((byte)'\n') - 1;
        }
        if (_currentLine > _maxLineBytes) Fail();
        return data.Length;
    }

    private void Fail() =>
        throw new IOException($"MCP sunucusu {_maxLineBytes} bayttan uzun bir mesaj gönderdi.");

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _inner.Dispose();
        base.Dispose(disposing);
    }
}
