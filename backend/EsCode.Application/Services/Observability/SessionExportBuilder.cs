using System.Text.Json;
using EsCode.Application.Models.Observability;
using EsCode.Domain.Entities;
using EsCode.Domain.Models;
using Doc = EsCode.Application.Models.Observability.SessionExportDocument;

namespace EsCode.Application.Services.Observability;

/// <summary>
/// Turns a session and its traces into the export document. Every text that came from the user, the model, a
/// tool, a hook or a provider goes through the <see cref="SecretRedactor"/>; tool calls on dotenv files are
/// replaced as a whole; long texts are capped.
/// </summary>
public static class SessionExportBuilder
{
    public const int MaxMessageChars = 20_000;
    public const int MaxReasoningChars = 4_000;
    public const int MaxToolChars = 2_000;
    public const string EnvFileOmitted = SecretRedactor.EnvFileOmitted;

    public static readonly IReadOnlyList<string> RedactionRules =
    [
        "private_key_blocks", "known_app_secrets", "api_session_token", "provider_key_formats", "bearer_basic_credentials",
        "url_credentials", "connection_string_passwords", "secret_named_values", "dotenv_blocks", "dotenv_file_tool_calls", "secret_source_marked_results", "high_entropy_values_near_secret_names",
        "home_directory"
    ];

    public static Doc Build(
        ChatSession session,
        IReadOnlyList<TurnTraceRecord> traces,
        AppSettings settings,
        IReadOnlyList<LlmProviderConfig> providers,
        SecretRedactor redactor,
        Doc.AppInfo app,
        DateTime nowUtc)
    {
        // Redact the whole text first, then cap: a cap first could cut a secret so that no rule recognises it.
        string R(string? text, int cap) => TraceText.Cap(redactor.Redact(text), cap);

        return new Doc
        {
            ExportedAtUtc = nowUtc,
            App = app,
            Session = new Doc.SessionInfo(
                session.Id, R(session.Title, 300), R(session.WorkspacePath, 1000), session.ActiveModeId, session.ProviderId,
                session.ModelId, session.CreatedAtUtc, session.UpdatedAtUtc, session.Messages.Count),
            Settings = SummarizeSettings(settings, providers, redactor),
            Messages = session.Messages.Select(m => new Doc.Message(
                m.Id, m.Role, m.CreatedAtUtc, m.ModeId, m.ModelId,
                R(m.ExpandedContent ?? m.Content, MaxMessageChars),
                string.IsNullOrEmpty(m.ReasoningContent) ? null : R(m.ReasoningContent, MaxReasoningChars),
                m.IsCompacted, m.PromptTokens, m.CompletionTokens, m.CacheReadTokens, m.CacheCreationTokens,
                m.EstimatedCostUsd, m.DurationSeconds,
                m.ToolCalls.Select(t => ExportToolCall(t, redactor)).ToList(),
                m.CreatedDiffs.Select(d => new Doc.Diff(R(d.RelativePath, 1000), d.AddedLines, d.RemovedLines, d.Status.ToString())).ToList()))
                .ToList(),
            Traces = traces.Select(t => RedactTrace(t, redactor)).ToList(),
            Redaction = new Doc.RedactionInfo([.. RedactionRules], MaxMessageChars, MaxToolChars, RequestTextsIncluded: false)
        };
    }

    private static Doc.ToolCall ExportToolCall(ToolExecutionRecord t, SecretRedactor redactor)
    {
        if (TouchesEnvFile(t.ArgumentsJson))
        {
            return new Doc.ToolCall(t.CallId, t.ToolName, t.Allowed, t.Success, t.DurationMs, EnvFileOmitted, EnvFileOmitted, false);
        }
        bool truncated = t.ArgumentsJson.Length > MaxToolChars || t.ResultContent.Length > MaxToolChars;
        return new Doc.ToolCall(
            t.CallId, t.ToolName, t.Allowed, t.Success, t.DurationMs,
            TraceText.Cap(redactor.Redact(t.ArgumentsJson), MaxToolChars),
            t.ContainsSecretsHint ? EnvFileOmitted : redactor.RedactToolText(t.ResultContent, MaxToolChars),
            truncated);
    }

    private static TurnTraceRecord RedactTrace(TurnTraceRecord t, SecretRedactor redactor)
    {
        // A deep copy through JSON, so the stored record is never changed.
        var copy = JsonSerializer.Deserialize<TurnTraceRecord>(JsonSerializer.Serialize(t))!;
        copy.ErrorMessage = copy.ErrorMessage is null ? null : redactor.Redact(copy.ErrorMessage);
        foreach (var call in copy.ModelCalls)
        {
            call.ErrorMessage = call.ErrorMessage is null ? null : redactor.Redact(call.ErrorMessage);
        }
        foreach (var tool in copy.ToolCalls)
        {
            if (SecretRedactor.ReferencesEnvFile(tool.ArgumentsPreview))
            {
                tool.ArgumentsPreview = EnvFileOmitted;
                tool.ResultPreview = EnvFileOmitted;
            }
            else
            {
                tool.ArgumentsPreview = redactor.Redact(tool.ArgumentsPreview);
                tool.ResultPreview = redactor.RedactToolText(tool.ResultPreview, int.MaxValue);
            }
            tool.Hooks = tool.Hooks.Select(h => RedactHook(h, redactor)).ToList();
        }
        copy.Events = copy.Events.Select(e => e with { Text = e.Text is null ? null : redactor.Redact(e.Text) }).ToList();
        return copy;
    }

    private static HookRunInfo RedactHook(HookRunInfo h, SecretRedactor redactor) =>
        h with { Name = redactor.Redact(h.Name), Message = h.Message is null ? null : redactor.RedactToolText(h.Message, MaxToolChars) };

    private static bool TouchesEnvFile(string? argumentsJson) => SecretRedactor.ArgumentsTouchEnvFile(argumentsJson);

    private static Doc.SettingsSummary SummarizeSettings(AppSettings s, IReadOnlyList<LlmProviderConfig> providers, SecretRedactor redactor) => new(
        s.DefaultProviderId, s.DefaultModelId, s.DefaultModeId, s.DefaultTemperature, s.DefaultMaxTokens,
        s.AllowAgentFileWrite, s.AllowAgentTerminal, s.TerminalApprovalPolicy, s.CommandAllowlist.Count,
        s.MaxModelRoundsPerTurn, s.MaxToolCallsPerTurn, s.AutoCompactEnabled, s.CompactionThresholdPercent,
        s.WebFetchAllowedDomains.Count, TraceRetention.Days(s), s.TraceStoreFullRequests,
        providers.Select(p => new Doc.ProviderSummary(
            p.Id, redactor.Redact(p.Name), p.Kind.ToString(), redactor.Redact(p.BaseUrl), p.IsLocal, p.HasApiKey, p.DefaultModel)).ToList());
}
