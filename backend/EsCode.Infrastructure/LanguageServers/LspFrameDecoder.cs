using System.Globalization;
using System.Text;

namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// Incremental decoder of the LSP base protocol: <c>Content-Length: N\r\n[other headers]\r\n\r\n</c> followed by N
/// bytes of UTF-8 JSON. Bytes are appended as they arrive; a message split over several reads, or several messages
/// in one read, both decode correctly.
/// </summary>
public sealed class LspFrameDecoder
{
    /// <summary>Largest accepted body; a server announcing more is treated as broken.</summary>
    public const int MaxContentLength = 64 * 1024 * 1024;

    private const int MaxHeaderBytes = 8 * 1024;
    private static readonly byte[] HeaderTerminator = "\r\n\r\n"u8.ToArray();

    private byte[] _buffer = new byte[8 * 1024];
    private int _count;

    /// <summary>Bytes received but not yet returned as a message.</summary>
    public int BufferedBytes => _count;

    public void Append(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return;
        if (_count + data.Length > _buffer.Length)
        {
            var size = _buffer.Length;
            while (size < _count + data.Length) size *= 2;
            Array.Resize(ref _buffer, size);
        }
        data.CopyTo(_buffer.AsSpan(_count));
        _count += data.Length;
    }

    /// <summary>Returns the next complete message body, or false when more bytes are needed.</summary>
    /// <exception cref="InvalidDataException">The header is malformed, too long, or announces too large a body.</exception>
    public bool TryReadMessage(out string message)
    {
        message = string.Empty;
        var available = _buffer.AsSpan(0, _count);
        int headerEnd = available.IndexOf(HeaderTerminator);
        if (headerEnd < 0)
        {
            if (_count > MaxHeaderBytes) throw new InvalidDataException("LSP header exceeds the size limit.");
            return false;
        }

        int contentLength = ParseContentLength(Encoding.ASCII.GetString(available[..headerEnd]));
        int bodyStart = headerEnd + HeaderTerminator.Length;
        if (_count - bodyStart < contentLength) return false;

        message = Encoding.UTF8.GetString(available.Slice(bodyStart, contentLength));
        int consumed = bodyStart + contentLength;
        available[consumed..].CopyTo(_buffer);
        _count -= consumed;
        return true;
    }

    /// <summary>Frames a JSON body for sending.</summary>
    public static byte[] Encode(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length.ToString(CultureInfo.InvariantCulture)}\r\n\r\n");
        var frame = new byte[header.Length + body.Length];
        header.CopyTo(frame, 0);
        body.CopyTo(frame, header.Length);
        return frame;
    }

    private static int ParseContentLength(string header)
    {
        foreach (var line in header.Split("\r\n"))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0 || !line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
            if (int.TryParse(line[(colon + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var length) &&
                length is >= 0 and <= MaxContentLength)
            {
                return length;
            }
            throw new InvalidDataException("Invalid LSP Content-Length header.");
        }
        throw new InvalidDataException("LSP message without a Content-Length header.");
    }
}
