using System.Text.Json;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services;

/// <summary>
/// Plan Markdown dosyalarının okunması, temizlenmesi, durum güncellenmesi ve eksik teslimat kontrolü.
/// </summary>
public static class PlanExecutionService
{
    private static readonly Regex HallucinatedPlanFooterRegex = new(
        @"(?im)^\s*(?:\*\*)?(?:Plan(?:ı|ımız)?\s+(?:saved|kaydedildi)|Plan\s+saved\s+under|Please\s+approve\s+to\s+begin|Başlamak\s+için\s+onay).*$",
        RegexOptions.Compiled);

    private static readonly Regex UncheckedPlanTaskLineRegex = new(
        @"^\s*[-*+]\s+\[\s\]\s+(.+)$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex BacktickedPathTokenRegex = new(
        @"`([A-Za-z0-9_./\\@-]+\.[A-Za-z0-9]{1,8})`",
        RegexOptions.Compiled);

    private static readonly HashSet<string> KnownTechTermsNotFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "next.js", "node.js", "vue.js", "react.js", "nest.js", "nestjs.js", "express.js",
        "socket.io", "three.js", "chart.js", "d3.js", "nuxt.js", "vite.js", "bun.js",
        "deno.js", "angular.js", "electron.js", "tailwind.css", "asp.net", "ado.net", "ef.core"
    };

    private static readonly HashSet<string> DeliverableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".json", ".css", ".scss", ".html",
        ".cs", ".csproj", ".sln", ".py", ".go", ".rs", ".java", ".kt", ".vue", ".svelte",
        ".astro", ".sql", ".prisma", ".graphql", ".yml", ".yaml", ".toml"
    };

    public static string CleanHallucinatedPlanLines(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return string.Empty;
        var cleaned = HallucinatedPlanFooterRegex.Replace(markdown, string.Empty);
        cleaned = Regex.Replace(cleaned, @"\n{3,}", "\n\n");
        return cleaned.Trim();
    }

    public static string SetPlanStatus(string markdown, string status)
    {
        var statusPattern = new Regex("(?im)^Status:\\s*.*$");
        if (statusPattern.IsMatch(markdown))
        {
            return statusPattern.Replace(markdown, $"Status: {status}", 1);
        }

        var content = markdown.TrimStart();
        var firstLineBreak = content.IndexOf('\n');
        return firstLineBreak >= 0
            ? content.Insert(firstLineBreak + 1, $"\nStatus: {status}\n")
            : $"{content}\n\nStatus: {status}\n";
    }

    public static string SetPlanComplete(string markdown)
    {
        var withoutOldTracking = Regex.Replace(
            markdown,
            @"(?ms)^## Execution tracking\s*\n.*$",
            string.Empty).TrimEnd();
        var checkedTasks = Regex.Replace(
            withoutOldTracking,
            @"(?m)^(\s*(?:[-*+]\s+|\d+[.)]\s+)\[)\s(\])",
            "$1x$2");
        return SetPlanStatus(checkedTasks, "Complete") +
               "\n\n## Execution tracking\n\n- [x] Complete the approved tasks\n- [x] Run the listed verification steps\n- [x] Review the final changes\n";
    }

    public static async Task<string?> TryFindUnfinishedSessionPlanPathAsync(
        ChatSession session,
        string workspace,
        IWorkspaceService workspaceService,
        CancellationToken ct)
    {
        for (int i = session.Messages.Count - 1; i >= 0; i--)
        {
            var msg = session.Messages[i];
            if (msg.ToolCalls is null) continue;

            foreach (var tc in msg.ToolCalls.AsEnumerable().Reverse())
            {
                if (tc.ToolName is not ("save_plan" or "update_plan") || !tc.Success) continue;
                try
                {
                    using var doc = JsonDocument.Parse(tc.ArgumentsJson);
                    if (doc.RootElement.TryGetProperty("path", out var pProp) && pProp.ValueKind == JsonValueKind.String)
                    {
                        var candidate = pProp.GetString()?.Replace('\\', '/');
                        if (!string.IsNullOrWhiteSpace(candidate) && candidate.StartsWith("plans/", StringComparison.OrdinalIgnoreCase))
                        {
                            var content = await workspaceService.ReadFileAsync(workspace, candidate, ct);
                            if (!Regex.IsMatch(content, @"(?im)^Status:\s*Complete\b"))
                            {
                                return candidate;
                            }
                            return null;
                        }
                    }
                }
                catch
                {
                    // Ignore missing/deleted plan file
                }
            }
        }
        return null;
    }

    public static List<string> FindMissingPlannedDeliverables(
        string workspace,
        string planMarkdown,
        IReadOnlyList<PendingDiffChange> createdDiffs)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(workspace) || string.IsNullOrWhiteSpace(planMarkdown))
        {
            return missing;
        }

        var trackingHeadingIdx = planMarkdown.IndexOf("## Execution tracking", StringComparison.OrdinalIgnoreCase);
        var planBody = trackingHeadingIdx >= 0 ? planMarkdown[..trackingHeadingIdx] : planMarkdown;

        var diffPaths = new HashSet<string>(
            createdDiffs.Select(d => d.RelativePath.Replace('\\', '/').TrimStart('/')),
            StringComparer.OrdinalIgnoreCase);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match lineMatch in UncheckedPlanTaskLineRegex.Matches(planBody))
        {
            var taskText = lineMatch.Groups[1].Value;
            foreach (Match tokenMatch in BacktickedPathTokenRegex.Matches(taskText))
            {
                var raw = tokenMatch.Groups[1].Value.Replace('\\', '/').Trim();
                while (raw.StartsWith("./", StringComparison.Ordinal)) raw = raw[2..];
                raw = raw.TrimStart('/');

                if (string.IsNullOrWhiteSpace(raw) ||
                    raw.StartsWith("plans/", StringComparison.OrdinalIgnoreCase) ||
                    raw.StartsWith("node_modules/", StringComparison.OrdinalIgnoreCase) ||
                    raw.StartsWith(".git/", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("..", StringComparison.Ordinal) ||
                    raw.Contains(':', StringComparison.Ordinal) ||
                    raw.IndexOfAny(['*', '?', '<', '>', '|', ' ']) >= 0 ||
                    KnownTechTermsNotFiles.Contains(raw))
                {
                    continue;
                }

                var ext = Path.GetExtension(raw);
                if (string.IsNullOrWhiteSpace(ext) || !DeliverableExtensions.Contains(ext))
                {
                    continue;
                }

                if (raw.All(c => char.IsDigit(c) || c is '.' or 'v' or 'V'))
                {
                    continue;
                }

                if (!seen.Add(raw) || diffPaths.Contains(raw))
                {
                    continue;
                }

                var fullDiskPath = Path.Combine(workspace, raw.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(fullDiskPath))
                {
                    missing.Add(raw);
                }
            }
        }

        return missing;
    }
}
