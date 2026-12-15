using System.Globalization;
using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Completion;
using EsCode.Application.Services.Observability;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.CodeIndex.Ask;

/// <summary>
/// Turns a sub-graph into the grounded context of a graph question: the files with short handles (<c>N1</c>…),
/// the edges between them with the file:line where the link occurs, and source snippets around the declarations
/// of the starting points and their direct neighbours. Secret and ignored files are listed by path only, never
/// with content (the same rules as inline completion, <see cref="InlineCompletionPathPolicy"/>), and every
/// snippet goes through <see cref="SecretRedactor"/>. All sizes are capped by <see cref="CodeGraphAskLimits"/>.
/// Read-only: files are only read.
/// </summary>
public sealed class CodeGraphAskContextBuilder
{
    private readonly IWorkspaceService _workspace;

    public CodeGraphAskContextBuilder(IWorkspaceService workspace) => _workspace = workspace;

    public async Task<CodeGraphAskContext> BuildAsync(
        CodeGraphResult graph,
        IReadOnlyList<WorkspaceRoot> roots,
        IReadOnlyCollection<string>? ignoredDirectories,
        CancellationToken ct = default)
    {
        var all = graph.Layers.SelectMany(l => l.Nodes.Select(n => (Node: n, Layer: l.Id))).ToList();
        var picked = all
            .OrderBy(x => x.Node.Depth)
            .ThenByDescending(x => x.Node.Seed)
            .Take(CodeGraphAskLimits.MaxPromptNodes)
            .ToList();
        bool truncated = picked.Count < all.Count;

        var handles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var handleOf = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < picked.Count; i++)
        {
            var handle = "N" + (i + 1).ToString(CultureInfo.InvariantCulture);
            handles[handle] = picked[i].Node.Id;
            handleOf[picked[i].Node.Id] = handle;
        }

        var secret = picked
            .Where(x => IsSecret(x.Node.Path, ignoredDirectories))
            .Select(x => x.Node.Id)
            .ToHashSet(StringComparer.Ordinal);

        var text = new StringBuilder();
        text.AppendLine("DOSYALAR (handle = kök:yol | bildirim | satır | katman | uzaklık):");
        foreach (var (node, layer) in picked)
        {
            var what = node.Symbol is null ? "dosya" : $"{node.Kind} {node.Symbol}";
            var distance = node.Seed ? "başlangıç" : $"uzaklık {node.Depth}";
            var hidden = secret.Contains(node.Id) ? " | gizli dosya: içerik gönderilmedi" : string.Empty;
            text.Append(CultureInfo.InvariantCulture, $"{handleOf[node.Id]} = {node.Id} | {what} | satır {node.Line} | {layer} | {distance}{hidden}").AppendLine();
        }

        var edges = graph.Edges
            .Where(e => handleOf.ContainsKey(e.From) && handleOf.ContainsKey(e.To))
            .OrderBy(e => Math.Min(DepthOf(picked, e.From), DepthOf(picked, e.To)))
            .ToList();
        if (edges.Count > CodeGraphAskLimits.MaxPromptEdges) truncated = true;
        edges = edges.Take(CodeGraphAskLimits.MaxPromptEdges).ToList();

        text.AppendLine();
        text.AppendLine("BAĞLANTILAR (A -> B: A, B'yi kullanır; yer = A'daki satır):");
        if (edges.Count == 0) text.AppendLine("(yok)");
        foreach (var edge in edges)
        {
            var from = picked.First(x => x.Node.Id == edge.From).Node;
            text.Append(CultureInfo.InvariantCulture, $"{handleOf[edge.From]} -> {handleOf[edge.To]} {edge.Kind} \"{OneLine(edge.Target, 80)}\" @ {from.Path}:{edge.Line}").AppendLine();
        }

        var (snippets, skipped, snippetsTruncated) = await ReadSnippetsAsync(picked.Select(x => x.Node).ToList(), roots, secret, ct);
        truncated |= snippetsTruncated;
        if (snippets.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("KAYNAK PARÇALARI:");
            foreach (var snippet in snippets)
            {
                text.Append(CultureInfo.InvariantCulture, $"--- {handleOf[snippet.NodeId]} {snippet.Path}:{snippet.StartLine}-{snippet.EndLine}").AppendLine();
                text.AppendLine(snippet.Text);
            }
        }

        return new CodeGraphAskContext(
            text.ToString().TrimEnd(),
            handles,
            picked.Select(x => x.Node.Id).ToList(),
            edges.Count,
            snippets,
            skipped,
            truncated);
    }

    /// <summary>Secret by name (keys, <c>.env*</c>, credentials) or below an ignored or build folder.</summary>
    public static bool IsSecret(string path, IReadOnlyCollection<string>? ignoredDirectories) =>
        SecretRedactor.IsEnvFilePath(path) || InlineCompletionPathPolicy.IsBlocked(path, ignoredDirectories);

    private async Task<(List<CodeGraphAskSnippet> Snippets, List<string> Skipped, bool Truncated)> ReadSnippetsAsync(
        List<CodeGraphNode> nodes,
        IReadOnlyList<WorkspaceRoot> roots,
        HashSet<string> secret,
        CancellationToken ct)
    {
        var snippets = new List<CodeGraphAskSnippet>();
        var skipped = nodes.Where(n => secret.Contains(n.Id)).Select(n => n.Id).ToList();
        int total = 0;
        bool truncated = false;

        var candidates = nodes.Where(n => n.Depth <= 1 && !secret.Contains(n.Id)).ToList();
        if (candidates.Count > CodeGraphAskLimits.MaxSnippetFiles) truncated = true;

        foreach (var node in candidates.Take(CodeGraphAskLimits.MaxSnippetFiles))
        {
            if (total >= CodeGraphAskLimits.MaxTotalSnippetChars)
            {
                truncated = true;
                break;
            }

            var root = roots.FirstOrDefault(r => string.Equals(r.Name, node.Root, StringComparison.Ordinal)) ??
                       (roots.Count == 1 ? roots[0] : null);
            if (root is null) continue;

            string content;
            try
            {
                content = await _workspace.ReadFileAsync(root.Path, node.Path, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                continue; // moved, deleted or unreadable since indexing: the graph still describes it
            }

            if (InlineCompletionPathPolicy.LooksBinary(content)) continue;

            var budget = Math.Min(CodeGraphAskLimits.MaxSnippetChars, CodeGraphAskLimits.MaxTotalSnippetChars - total);
            var snippet = Cut(node, content, budget);
            if (snippet is null) continue;
            snippets.Add(snippet);
            total += snippet.Text.Length;
        }

        return (snippets, skipped, truncated);
    }

    /// <summary>The lines around the node's declaration, numbered, redacted and cut to <paramref name="budget"/> characters.</summary>
    private static CodeGraphAskSnippet? Cut(CodeGraphNode node, string content, int budget)
    {
        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length == 0 || budget <= 0) return null;

        int start = Math.Clamp(node.Line - CodeGraphAskLimits.SnippetLinesBefore, 1, lines.Length);
        int end = Math.Min(lines.Length, start + CodeGraphAskLimits.MaxSnippetLines - 1);
        var text = new StringBuilder();
        int last = start - 1;
        for (int line = start; line <= end; line++)
        {
            var row = string.Create(CultureInfo.InvariantCulture, $"{line}| {OneLine(lines[line - 1], CodeGraphAskLimits.MaxLineChars)}");
            if (text.Length + row.Length + 1 > budget) break;
            text.AppendLine(row);
            last = line;
        }

        if (last < start) return null;
        var redacted = SecretRedactor.PatternsOnly.Redact(text.ToString().TrimEnd());
        return new CodeGraphAskSnippet(node.Id, node.Path, start, last, redacted);
    }

    private static int DepthOf(List<(CodeGraphNode Node, string Layer)> picked, string id) =>
        picked.FirstOrDefault(x => x.Node.Id == id).Node?.Depth ?? int.MaxValue;

    private static string OneLine(string text, int max)
    {
        var flat = text.Replace('\t', ' ').TrimEnd();
        return flat.Length <= max ? flat : flat[..(max - 1)] + "…";
    }
}
