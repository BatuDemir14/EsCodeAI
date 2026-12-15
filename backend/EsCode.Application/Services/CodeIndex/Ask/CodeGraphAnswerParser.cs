using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Models;

namespace EsCode.Application.Services.CodeIndex.Ask;

/// <summary>
/// Reads a model's answer to a graph question. The JSON the prompt asks for is found anywhere in the text
/// (inside a code fence, after reasoning, with comments or trailing commas, under Turkish or snake_case keys);
/// references are resolved to graph nodes and anything outside the graph is dropped from the highlight. When no
/// usable JSON is there — small local models often answer in prose — the text itself becomes the summary and
/// the files it mentions (handles, paths, path:line) become its links. Never throws.
/// </summary>
public static partial class CodeGraphAnswerParser
{
    private static readonly JsonDocumentOptions Lenient = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 16
    };

    private static readonly string[] SummaryKeys = ["summary", "özet", "ozet", "answer", "cevap", "yanit", "yanıt"];
    private static readonly string[] DoesKeys = ["whatItDoes", "what_it_does", "does", "neYapiyor", "ne_yapiyor", "responsibilities", "bullets"];
    private static readonly string[] ConnectionKeys = ["connections", "connectedTo", "connected_to", "baglantilar", "bağlantılar", "links"];
    private static readonly string[] FlowKeys = ["flow", "callChain", "call_chain", "akis", "akış", "chain"];
    private static readonly string[] NodeKeys = ["nodes", "nodeIds", "node_ids", "references", "files"];

    /// <param name="truncated">The model stopped at the output limit (finish reason <c>length</c>).</param>
    public static CodeGraphAnswer Parse(string? raw, CodeGraphResult graph, CodeGraphAskContext context, bool truncated = false)
    {
        var resolver = new CodeGraphReferenceResolver(graph, context.Handles);
        var text = Clean(raw ?? string.Empty);
        var answer = Read(text, resolver) with { Truncated = truncated };
        string Names(string s) => CodeGraphHandleText.Replace(s, context.Handles, resolver);
        return answer with
        {
            Summary = Names(answer.Summary),
            WhatItDoes = answer.WhatItDoes.Select(Names).ToList(),
            Connections = answer.Connections.Select(l => l with { Note = l.Note is null ? null : Names(l.Note) }).ToList()
        };
    }

    private static CodeGraphAnswer Read(string text, CodeGraphReferenceResolver resolver)
    {
        var rawText = Cap(text, CodeGraphAskLimits.MaxRawTextChars);
        foreach (var (candidate, length) in JsonCandidates(text))
        {
            // JSON quoted inside a markdown answer (an example, one connection) is not the answer itself.
            var outside = text.Length - length;
            if (outside > Math.Max(200, length / 2)) continue;

            JsonElement root;
            try
            {
                root = JsonElement.Parse(candidate, Lenient);
            }
            catch (JsonException)
            {
                continue;
            }

            if (root.ValueKind != JsonValueKind.Object) continue;
            var answer = FromJson(root, resolver, rawText);
            if (answer is not null) return answer;
        }

        return FromText(text, resolver, rawText);
    }

    /// <summary>Removes reasoning blocks (<c>&lt;think&gt;…&lt;/think&gt;</c>) and surrounding whitespace.</summary>
    public static string Clean(string raw)
    {
        var text = ThinkBlock().Replace(raw, string.Empty);
        int open = text.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        if (open >= 0) text = text[..open]; // reasoning that never ended: nothing after it is an answer
        return text.Trim();
    }

    private static CodeGraphAnswer? FromJson(JsonElement root, CodeGraphReferenceResolver resolver, string rawText)
    {
        var summary = Cap(StringOf(Find(root, SummaryKeys)), 2000);
        var does = StringsOf(Find(root, DoesKeys)).Select(s => Cap(s, 400)).Take(10).ToList();
        if (summary.Length == 0 && does.Count == 0) return null;

        var referenced = new List<string>();
        var connections = new List<CodeGraphAnswerLink>();
        if (Find(root, ConnectionKeys) is { ValueKind: JsonValueKind.Array } list)
        {
            foreach (var item in list.EnumerateArray().Take(20))
            {
                var link = LinkOf(item, resolver);
                if (link is null) continue;
                connections.Add(link);
                if (link.NodeId is not null) referenced.Add(link.NodeId);
            }
        }

        var flow = FlowOf(Find(root, FlowKeys)).Select(resolver.Resolve).OfType<CodeGraphNode>().Select(n => n.Id).ToList();
        flow = flow.Where((id, i) => i == 0 || flow[i - 1] != id).Take(8).ToList();
        referenced.AddRange(flow);
        referenced.AddRange(StringsOf(Find(root, NodeKeys)).Select(resolver.Resolve).OfType<CodeGraphNode>().Select(n => n.Id));

        if (summary.Length == 0) summary = does[0];
        return new CodeGraphAnswer(true, summary, does, connections, flow, referenced.Distinct(StringComparer.Ordinal).ToList(), rawText);
    }

    private static CodeGraphAnswerLink? LinkOf(JsonElement item, CodeGraphReferenceResolver resolver)
    {
        if (item.ValueKind == JsonValueKind.String)
        {
            var node = resolver.Resolve(item.GetString());
            return node is null ? null : Link("other", node, null, null, null);
        }
        if (item.ValueKind != JsonValueKind.Object) return null;

        var reference = StringOf(Find(item, ["node", "nodeId", "id", "handle", "name", "target"]));
        var file = StringOf(Find(item, ["file", "path", "location"]));
        var line = LineOf(Find(item, ["line", "satir", "satır"])) ?? LineIn(file);
        var resolved = resolver.Resolve(reference) ?? resolver.Resolve(file);
        var relation = Relation(StringOf(Find(item, ["relation", "kind", "type", "role", "ilişki", "iliski"])));
        var note = StringOf(Find(item, ["note", "why", "description", "aciklama", "açıklama", "reason"]));
        if (resolved is not null) return Link(relation, resolved, file, line, note);

        var path = CodeGraphReferenceResolver.StripLine(file);
        if (path.Length == 0) return null; // names nothing that can be opened or highlighted
        return new CodeGraphAnswerLink(relation, null, reference.Length > 0 ? reference : CodeGraphReferenceResolver.FileName(path), path, Math.Max(1, line ?? 1), Cap(note, 300));
    }

    private static CodeGraphAnswerLink Link(string relation, CodeGraphNode node, string? file, int? line, string? note)
    {
        // The node's own file wins over a path the model may have garbled; its line is kept when the model gave none.
        var sameFile = string.IsNullOrEmpty(file) ||
                       CodeGraphReferenceResolver.StripLine(file).Replace('\\', '/').EndsWith(node.Path, StringComparison.OrdinalIgnoreCase);
        var label = node.Symbol ?? CodeGraphReferenceResolver.FileName(node.Path);
        return new CodeGraphAnswerLink(relation, node.Id, label, node.Path, sameFile && line is > 0 ? line.Value : node.Line, string.IsNullOrWhiteSpace(note) ? null : Cap(note, 300));
    }

    private static CodeGraphAnswer FromText(string text, CodeGraphReferenceResolver resolver, string rawText)
    {
        var referenced = new List<string>();
        var connections = new List<CodeGraphAnswerLink>();
        foreach (Match match in Reference().Matches(text))
        {
            var node = resolver.Resolve(match.Value);
            if (node is null || referenced.Contains(node.Id)) continue;
            referenced.Add(node.Id);
            connections.Add(Link("other", node, match.Value, LineIn(match.Value), null));
            if (connections.Count >= 12) break;
        }

        // JSON cut off by the token limit: its summary is still the best plain-language part. Anything else is
        // prose (usually markdown) and is kept whole: the desktop renders it.
        var field = text.TrimStart('`', ' ', '\n', '\r').StartsWith('{') || text.StartsWith("json", StringComparison.OrdinalIgnoreCase)
            ? SummaryField().Match(text)
            : Match.Empty;
        var summary = field.Success ? Cap(Unescape(field.Groups["value"].Value), 2000)
            : text.Length == 0 ? "Model boş yanıt döndürdü." : Cap(text, CodeGraphAskLimits.MaxProseChars);
        return new CodeGraphAnswer(false, summary, [], connections, [], referenced, rawText);
    }

    /// <summary>Fenced blocks first, then every balanced <c>{…}</c> in order (strings and escapes respected).</summary>
    private static IEnumerable<(string Json, int Length)> JsonCandidates(string text)
    {
        foreach (Match fence in Fence().Matches(text))
        {
            yield return (fence.Groups["body"].Value, fence.Length);
        }

        int start = text.IndexOf('{');
        int tries = 0;
        while (start >= 0 && tries++ < 8)
        {
            int end = BalancedEnd(text, start);
            if (end < 0)
            {
                yield return (text[start..], text.Length - start); // cut off: the lenient parse may still fail, then prose
                yield break;
            }
            yield return (text[start..(end + 1)], end + 1 - start);
            start = text.IndexOf('{', end + 1);
        }
    }

    private static int BalancedEnd(string text, int start)
    {
        int depth = 0;
        bool inString = false;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (inString)
            {
                if (c == '\\') i++;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"') inString = true;
            else if (c == '{') depth++;
            else if (c == '}' && --depth == 0) return i;
        }
        return -1;
    }

    private static JsonElement? Find(JsonElement obj, string[] keys)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in obj.EnumerateObject())
        {
            if (keys.Any(k => string.Equals(k, property.Name, StringComparison.OrdinalIgnoreCase))) return property.Value;
        }
        return null;
    }

    private static string StringOf(JsonElement? value) => value switch
    {
        { ValueKind: JsonValueKind.String } v => v.GetString()?.Trim() ?? string.Empty,
        { ValueKind: JsonValueKind.Number } v => v.GetRawText(),
        { ValueKind: JsonValueKind.Array } v => string.Join(" ", v.EnumerateArray().Select(e => StringOf(e)).Where(s => s.Length > 0)),
        _ => string.Empty
    };

    private static List<string> StringsOf(JsonElement? value) => value switch
    {
        { ValueKind: JsonValueKind.Array } v => v.EnumerateArray()
            .Select(e => e.ValueKind == JsonValueKind.Object ? StringOf(Find(e, ["text", "node", "id", "name", "summary"])) : StringOf(e))
            .Where(s => s.Length > 0).ToList(),
        { ValueKind: JsonValueKind.String } v => (v.GetString() ?? string.Empty)
            .Split('\n').Select(s => s.Trim().TrimStart('-', '*', '•', ' ')).Where(s => s.Length > 0).ToList(),
        _ => []
    };

    private static IEnumerable<string> FlowOf(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.String } v
            ? FlowSeparator().Split(v.GetString() ?? string.Empty).Select(s => s.Trim()).Where(s => s.Length > 0)
            : StringsOf(value);

    private static int? LineOf(JsonElement? value) => value switch
    {
        { ValueKind: JsonValueKind.Number } v when v.TryGetInt32(out var n) && n > 0 => n,
        { ValueKind: JsonValueKind.String } v when int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 => n,
        _ => null
    };

    private static int? LineIn(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        var m = TrailingLine().Match(reference);
        return m.Success && int.TryParse(m.Groups["line"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    }

    private static string Relation(string text)
    {
        var t = text.ToLowerInvariant();
        if (t.Contains("caller") || t.Contains("çağıran") || t.Contains("cagiran")) return "caller";
        if (t.Contains("consumer") || t.Contains("kullanan") || t.Contains("dependent")) return "consumer";
        if (t.Contains("callee") || t.Contains("çağrılan") || t.Contains("cagrilan") || t.Contains("calls")) return "callee";
        if (t.Contains("depend") || t.Contains("bağımlı") || t.Contains("import") || t.Contains("uses")) return "dependency";
        return "other";
    }

    private static string Unescape(string value)
    {
        try
        {
            return JsonElement.Parse("\"" + value + "\"").GetString() ?? value;
        }
        catch (JsonException)
        {
            return value;
        }
    }

    private static string Cap(string? text, int max)
    {
        var t = (text ?? string.Empty).Trim();
        return t.Length <= max ? t : t[..(max - 1)] + "…";
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ThinkBlock();

    [GeneratedRegex(@"```(?:json|JSON)?\s*(?<body>\{.*?\})\s*```", RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Fence();

    [GeneratedRegex(@"\s*(?:->|→|=>|>)\s*", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FlowSeparator();

    [GeneratedRegex(@"""(?:summary|özet|ozet)""\s*:\s*""(?<value>(?:[^""\\]|\\.)+)""", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SummaryField();

    [GeneratedRegex(@":(?<line>\d+)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TrailingLine();

    /// <summary>Handles (<c>N12</c>) and path-like words (<c>src/a/b.ts</c>, <c>root:src/b.cs:12</c>, <c>b.ts</c>).</summary>
    [GeneratedRegex(@"\bN\d{1,3}\b|[\w.\-]+(?::[\w.\-/]+)?(?:/[\w.\-]+)*\.[A-Za-z]{1,5}(?::\d+)?", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Reference();
}
