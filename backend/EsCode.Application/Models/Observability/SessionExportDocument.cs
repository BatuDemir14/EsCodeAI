namespace EsCode.Application.Models.Observability;

/// <summary>
/// The machine-readable session export (<see cref="Schema"/>, version <see cref="CurrentSchemaVersion"/>). Every
/// free-text field was passed through the secret redactor and long texts were capped; the database file, the key
/// store and full request texts are never part of it.
/// </summary>
public sealed class SessionExportDocument
{
    public const string Schema = "escode.session-export";
    public const int CurrentSchemaVersion = 1;

    public string SchemaName { get; init; } = Schema;
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public DateTime ExportedAtUtc { get; init; }
    public required AppInfo App { get; init; }
    public required SessionInfo Session { get; init; }
    public required SettingsSummary Settings { get; init; }
    public List<Message> Messages { get; init; } = [];
    public List<TurnTraceRecord> Traces { get; init; } = [];
    public required RedactionInfo Redaction { get; init; }

    public sealed record AppInfo(string Name, string Version, string Os, string Architecture, string Runtime);

    public sealed record SessionInfo(
        string Id, string Title, string Workspace, string ActiveModeId, string? ProviderId, string? ModelId,
        DateTime CreatedAtUtc, DateTime UpdatedAtUtc, int MessageCount);

    public sealed record ProviderSummary(string Id, string Name, string Kind, string BaseUrl, bool IsLocal, bool HasApiKey, string DefaultModel);

    public sealed record SettingsSummary(
        string DefaultProviderId, string DefaultModelId, string DefaultModeId, double Temperature, int MaxTokens,
        bool AllowAgentFileWrite, bool AllowAgentTerminal, string TerminalApprovalPolicy, int CommandAllowlistCount,
        int MaxModelRoundsPerTurn, int MaxToolCallsPerTurn, bool AutoCompactEnabled, int CompactionThresholdPercent,
        int WebFetchAllowedDomainCount, int TraceRetentionDays, bool TraceStoreFullRequests, List<ProviderSummary> Providers);

    public sealed record ToolCall(
        string CallId, string Name, bool Allowed, bool Success, long DurationMs, string Arguments, string Result, bool Truncated);

    public sealed record Diff(string Path, int AddedLines, int RemovedLines, string Status);

    public sealed record Message(
        string Id, string Role, DateTime CreatedAtUtc, string ModeId, string? ModelId, string Content, string? Reasoning,
        bool IsCompacted, int PromptTokens, int CompletionTokens, int CacheReadTokens, int CacheWriteTokens,
        decimal? EstimatedCostUsd, int DurationSeconds, List<ToolCall> ToolCalls, List<Diff> Diffs);

    /// <param name="Rules">Names of the redaction rules that were applied.</param>
    /// <param name="MaxMessageChars">Message texts longer than this were cut.</param>
    /// <param name="MaxToolChars">Tool arguments and results longer than this were cut.</param>
    public sealed record RedactionInfo(List<string> Rules, int MaxMessageChars, int MaxToolChars, bool RequestTextsIncluded);
}
