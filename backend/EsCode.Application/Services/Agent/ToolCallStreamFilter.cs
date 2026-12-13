using System.Text;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// Removes <c>&lt;tool_call&gt;...&lt;/tool_call&gt;</c> blocks from streamed text so the internal text
/// tool protocol never reaches the UI or the persisted message. Stateful: a tag may be split across any
/// number of chunks. An unterminated block is dropped; a partial tag that never completes is released by
/// <see cref="Flush"/> because it was ordinary text.
/// </summary>
public sealed class ToolCallStreamFilter
{
    private const string OpenTag = "<tool_call>";
    private const string CloseTag = "</tool_call>";

    private readonly StringBuilder _held = new();
    private bool _insideBlock;

    /// <summary>Feeds the next chunk and returns the part of it (plus earlier held text) that is safe to show.</summary>
    public string Append(string chunk)
    {
        if (string.IsNullOrEmpty(chunk)) return string.Empty;

        _held.Append(chunk);
        var text = _held.ToString();
        _held.Clear();

        var visible = new StringBuilder();
        var position = 0;
        while (position < text.Length)
        {
            var tag = _insideBlock ? CloseTag : OpenTag;
            var tagIndex = text.IndexOf(tag, position, StringComparison.OrdinalIgnoreCase);
            if (tagIndex >= 0)
            {
                if (!_insideBlock) visible.Append(text, position, tagIndex - position);
                position = tagIndex + tag.Length;
                _insideBlock = !_insideBlock;
                continue;
            }

            // No complete tag left: keep back only a tail that could still grow into the tag.
            var keep = PartialTagLength(text, position, tag);
            if (!_insideBlock) visible.Append(text, position, text.Length - position - keep);
            _held.Append(text, text.Length - keep, keep);
            break;
        }

        return visible.ToString();
    }

    /// <summary>Call at the end of the stream. Returns held text that turned out not to be a tag.</summary>
    public string Flush()
    {
        var rest = _insideBlock ? string.Empty : _held.ToString();
        _held.Clear();
        _insideBlock = false;
        return rest;
    }

    /// <summary>Removes complete and unterminated tool-call blocks from a finished text.</summary>
    public static string Strip(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var filter = new ToolCallStreamFilter();
        return filter.Append(text) + filter.Flush();
    }

    /// <summary>Length of the longest suffix of <paramref name="text"/> (from <paramref name="start"/>) that is a proper prefix of <paramref name="tag"/>.</summary>
    private static int PartialTagLength(string text, int start, string tag)
    {
        var max = Math.Min(tag.Length - 1, text.Length - start);
        for (var length = max; length > 0; length--)
        {
            if (string.Compare(text, text.Length - length, tag, 0, length, StringComparison.OrdinalIgnoreCase) == 0)
            {
                return length;
            }
        }
        return 0;
    }
}
