using System.Globalization;
using System.Text;
using EsCode.Application.Models.Observability;

namespace EsCode.Application.Services.Observability;

/// <summary>The human-readable summary of an export: the same (already redacted) document, rendered as Markdown.</summary>
public static class SessionExportMarkdown
{
    private const int MaxToolLineChars = 300;

    public static string Render(SessionExportDocument doc)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine($"# EsCode oturum dökümü: {OneLine(doc.Session.Title)}");
        sb.AppendLine();
        sb.AppendLine($"- Dışa aktarma: {doc.ExportedAtUtc.ToString("u", inv)} (şema {doc.SchemaName} v{doc.SchemaVersion})");
        sb.AppendLine($"- Uygulama: {doc.App.Name} {doc.App.Version} · {doc.App.Os} ({doc.App.Architecture}) · {doc.App.Runtime}");
        sb.AppendLine($"- Çalışma alanı: `{doc.Session.Workspace}` · mod: {doc.Session.ActiveModeId} · model: {doc.Session.ModelId ?? "-"}");
        sb.AppendLine($"- Mesaj: {doc.Messages.Count} · tur izi: {doc.Traces.Count}");
        sb.AppendLine($"- Gizlenenler: {string.Join(", ", doc.Redaction.Rules)}");
        sb.AppendLine();

        sb.AppendLine("## Ayarlar (özet)");
        var s = doc.Settings;
        sb.AppendLine($"- Varsayılan model: {s.DefaultProviderId} / {s.DefaultModelId}, sıcaklık {s.Temperature.ToString(inv)}, en fazla {s.MaxTokens} token");
        sb.AppendLine($"- Dosya yazma: {YesNo(s.AllowAgentFileWrite)}, terminal: {YesNo(s.AllowAgentTerminal)} ({s.TerminalApprovalPolicy}), izinli komut: {s.CommandAllowlistCount}");
        sb.AppendLine($"- Tur sınırları: {s.MaxModelRoundsPerTurn} model turu, {s.MaxToolCallsPerTurn} araç çağrısı; otomatik özet: {YesNo(s.AutoCompactEnabled)} (%{s.CompactionThresholdPercent})");
        foreach (var p in s.Providers)
        {
            sb.AppendLine($"- Sağlayıcı {p.Name} ({p.Kind}, {(p.IsLocal ? "yerel" : "uzak")}): {p.BaseUrl}, anahtar {(p.HasApiKey ? "kayıtlı" : "yok")}");
        }
        sb.AppendLine();

        sb.AppendLine("## Tur izleri");
        if (doc.Traces.Count == 0) sb.AppendLine("_Kayıtlı tur izi yok._");
        foreach (var t in doc.Traces)
        {
            sb.AppendLine($"### {t.StartedAtUtc.ToString("u", inv)} · {t.Outcome}{(t.StopReason is null ? string.Empty : $" ({t.StopReason})")}");
            sb.AppendLine($"{t.ModelId} · {t.DurationMs} ms · {t.PromptTokens}+{t.CompletionTokens} token · önbellek {t.CacheReadTokens} okuma / {t.CacheWriteTokens} yazma · {Cost(t.EstimatedCostUsd)}");
            if (t.ErrorMessage is not null) sb.AppendLine($"> Hata ({t.ErrorKind}): {OneLine(t.ErrorMessage)}");
            sb.AppendLine();
            sb.AppendLine("| # | Tür | Ad | Başlangıç | Süre | Token | Sonuç |");
            sb.AppendLine("|---:|---|---|---:|---:|---|---|");
            foreach (var c in t.ModelCalls)
            {
                var retries = c.Retries.Count > 0 ? $", {c.Retries.Count} yeniden deneme ({string.Join("/", c.Retries.Select(r => r.ErrorKind))})" : string.Empty;
                sb.AppendLine($"| {c.Index} | model ({c.Kind}) | {c.ModelId} | {c.StartOffsetMs} ms | {c.DurationMs} ms | {c.PromptTokens}+{c.CompletionTokens}{(c.TokensEstimated ? " (tahmini)" : string.Empty)} | {c.Outcome}{retries}{(c.ErrorKind is null ? string.Empty : $" {c.ErrorKind}")} |");
            }
            foreach (var tool in t.ToolCalls)
            {
                var decision = tool.DecidedBy is null ? tool.Decision : $"{tool.Decision} ({tool.DecidedBy})";
                sb.AppendLine($"| {tool.ModelCallIndex} | araç | {tool.Name} | {tool.StartOffsetMs} ms | {tool.DurationMs} ms | | {tool.Outcome}, {decision}{(tool.Hooks.Count > 0 ? $", {tool.Hooks.Count} hook" : string.Empty)} |");
            }
            foreach (var e in t.Events)
            {
                sb.AppendLine($"| | olay | {e.Type} | {e.OffsetMs} ms | | | {Cell(e.Text)} |");
            }
            sb.AppendLine();
        }

        sb.AppendLine("## Mesajlar");
        foreach (var m in doc.Messages)
        {
            sb.AppendLine($"### {RoleLabel(m.Role)} · {m.CreatedAtUtc.ToString("u", inv)}{(m.IsCompacted ? " · özetlendi" : string.Empty)}");
            sb.AppendLine();
            sb.AppendLine(m.Content);
            sb.AppendLine();
            foreach (var tool in m.ToolCalls)
            {
                sb.AppendLine($"- `{tool.Name}` {(tool.Allowed ? (tool.Success ? "ok" : "hata") : "reddedildi")} ({tool.DurationMs} ms): `{Cell(TraceText.Cap(tool.Arguments, MaxToolLineChars))}`");
            }
            foreach (var diff in m.Diffs)
            {
                sb.AppendLine($"- Değişiklik: `{diff.Path}` +{diff.AddedLines}/-{diff.RemovedLines} ({diff.Status})");
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string RoleLabel(string role) => role switch
    {
        "user" => "Kullanıcı",
        "assistant" => "Asistan",
        "summary" => "Özet",
        _ => role
    };

    private static string YesNo(bool value) => value ? "açık" : "kapalı";

    private static string Cost(decimal? usd) =>
        usd is { } v ? "$" + v.ToString("0.####", CultureInfo.InvariantCulture) : "maliyet bilinmiyor";

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");

    private static string Cell(string? text) => OneLine(text ?? string.Empty).Replace("|", "\\|", StringComparison.Ordinal).Replace("`", "'", StringComparison.Ordinal);
}
