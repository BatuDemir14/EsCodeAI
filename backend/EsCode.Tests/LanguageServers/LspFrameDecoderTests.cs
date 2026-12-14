using System.Text;
using EsCode.Infrastructure.LanguageServers;

namespace EsCode.Tests.LanguageServers;

/// <summary>LSP base-protocol framing: Content-Length header, split and combined messages (issue #17, mandatory unit test).</summary>
public sealed class LspFrameDecoderTests
{
    private static List<string> Drain(LspFrameDecoder decoder)
    {
        var messages = new List<string>();
        while (decoder.TryReadMessage(out var message)) messages.Add(message);
        return messages;
    }

    [Fact]
    public void SingleMessage_IsDecoded()
    {
        var decoder = new LspFrameDecoder();
        decoder.Append(LspFrameDecoder.Encode("{\"jsonrpc\":\"2.0\",\"method\":\"x\"}"));

        Assert.Equal(["{\"jsonrpc\":\"2.0\",\"method\":\"x\"}"], Drain(decoder));
        Assert.Equal(0, decoder.BufferedBytes);
    }

    [Fact]
    public void MessageSplitIntoSingleBytes_IsDecodedOnlyWhenComplete()
    {
        var frame = LspFrameDecoder.Encode("{\"id\":1,\"result\":{\"a\":\"ğüşıöç → 😀\"}}");
        var decoder = new LspFrameDecoder();
        var seen = new List<string>();
        for (int i = 0; i < frame.Length; i++)
        {
            decoder.Append(frame.AsSpan(i, 1));
            var drained = Drain(decoder);
            if (i < frame.Length - 1) Assert.Empty(drained);
            seen.AddRange(drained);
        }

        Assert.Equal(["{\"id\":1,\"result\":{\"a\":\"ğüşıöç → 😀\"}}"], seen);
    }

    [Fact]
    public void HeaderSplitAcrossReads_AndBodySplitAcrossReads_AreDecoded()
    {
        var frame = LspFrameDecoder.Encode("{\"n\":42}");
        var decoder = new LspFrameDecoder();
        decoder.Append(frame.AsSpan(0, 7)); // "Content"
        Assert.Empty(Drain(decoder));
        decoder.Append(frame.AsSpan(7, frame.Length - 7 - 3));
        Assert.Empty(Drain(decoder));
        decoder.Append(frame.AsSpan(frame.Length - 3));
        Assert.Equal(["{\"n\":42}"], Drain(decoder));
    }

    [Fact]
    public void SeveralMessagesInOneRead_AndATrailingPartial_AreDecodedInOrder()
    {
        var bytes = LspFrameDecoder.Encode("{\"a\":1}")
            .Concat(LspFrameDecoder.Encode("{\"b\":2}"))
            .Concat(LspFrameDecoder.Encode("{\"c\":3}").Take(10))
            .ToArray();
        var decoder = new LspFrameDecoder();
        decoder.Append(bytes);

        Assert.Equal(["{\"a\":1}", "{\"b\":2}"], Drain(decoder));
        decoder.Append(LspFrameDecoder.Encode("{\"c\":3}").AsSpan(10));
        Assert.Equal(["{\"c\":3}"], Drain(decoder));
    }

    [Fact]
    public void ExtraHeaders_AndLowerCaseName_AreAccepted()
    {
        var body = "{\"ok\":true}";
        var raw = $"content-type: application/vscode-jsonrpc; charset=utf-8\r\ncontent-length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";
        var decoder = new LspFrameDecoder();
        decoder.Append(Encoding.UTF8.GetBytes(raw));

        Assert.Equal([body], Drain(decoder));
    }

    [Fact]
    public void ContentLengthCountsBytes_NotCharacters()
    {
        var frame = LspFrameDecoder.Encode("\"ş\"");
        Assert.StartsWith("Content-Length: 4\r\n\r\n", Encoding.ASCII.GetString(frame));
    }

    [Theory]
    [InlineData("Content-Type: x\r\n\r\n{}")]
    [InlineData("Content-Length: abc\r\n\r\n{}")]
    [InlineData("Content-Length: 999999999999\r\n\r\n{}")]
    public void MalformedHeaders_AreRejected(string raw)
    {
        var decoder = new LspFrameDecoder();
        decoder.Append(Encoding.ASCII.GetBytes(raw));
        Assert.Throws<InvalidDataException>(() => decoder.TryReadMessage(out _));
    }

    [Fact]
    public void EndlessHeader_IsRejected()
    {
        var decoder = new LspFrameDecoder();
        decoder.Append(Encoding.ASCII.GetBytes(new string('x', 9000)));
        Assert.Throws<InvalidDataException>(() => decoder.TryReadMessage(out _));
    }
}
