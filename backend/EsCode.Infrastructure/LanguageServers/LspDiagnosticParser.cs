using System.Globalization;
using System.Text.Json;
using EsCode.Application.Models;

namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// Reads the parameters of <c>textDocument/publishDiagnostics</c>. Tolerant of what servers really send (missing
/// severity, numeric or string codes, missing ranges); converts 0-based positions to the editor's 1-based ones and
/// caps how much of a server's output is kept.
/// </summary>
public static class LspDiagnosticParser
{
    public const int MaxDiagnosticsPerFile = 500;
    public const int MaxStoredMessageChars = 2000;

    public static (string? Uri, IReadOnlyList<DiagnosticEntry> Diagnostics) Parse(JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object) return (null, []);
        var uri = parameters.TryGetProperty("uri", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        if (!parameters.TryGetProperty("diagnostics", out var list) || list.ValueKind != JsonValueKind.Array) return (uri, []);

        var result = new List<DiagnosticEntry>();
        foreach (var item in list.EnumerateArray())
        {
            if (result.Count >= MaxDiagnosticsPerFile) break;
            if (item.ValueKind != JsonValueKind.Object) continue;
            var message = item.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(message)) continue;

            var (line, column, endLine, endColumn) = ReadRange(item);
            result.Add(new DiagnosticEntry(
                line,
                column,
                endLine,
                endColumn,
                DiagnosticSeverities.FromLsp(item.TryGetProperty("severity", out var s) && s.TryGetInt32(out var sev) ? sev : null),
                message.Length <= MaxStoredMessageChars ? message : message[..MaxStoredMessageChars],
                ReadText(item, "source"),
                ReadText(item, "code")));
        }
        return (uri, result);
    }

    private static (int Line, int Column, int EndLine, int EndColumn) ReadRange(JsonElement item)
    {
        if (!item.TryGetProperty("range", out var range) || range.ValueKind != JsonValueKind.Object) return (1, 1, 1, 1);
        var (line, column) = ReadPosition(range, "start");
        var (endLine, endColumn) = ReadPosition(range, "end");
        if (endLine < line || (endLine == line && endColumn < column)) (endLine, endColumn) = (line, column);
        return (line, column, endLine, endColumn);
    }

    private static (int Line, int Column) ReadPosition(JsonElement range, string name)
    {
        if (!range.TryGetProperty(name, out var position) || position.ValueKind != JsonValueKind.Object) return (1, 1);
        int line = position.TryGetProperty("line", out var l) && l.TryGetInt32(out var lv) ? lv : 0;
        int character = position.TryGetProperty("character", out var c) && c.TryGetInt32(out var cv) ? cv : 0;
        return (Math.Max(0, line) + 1, Math.Max(0, character) + 1);
    }

    private static string? ReadText(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value)) return null;
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.TryGetInt64(out var n) ? n.ToString(CultureInfo.InvariantCulture) : value.GetRawText(),
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Length <= 100 ? text : text[..100];
    }
}
