using EsCode.Domain.Enums;

namespace EsCode.Domain.Entities;

public sealed class LlmProviderConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public LlmProviderKind Kind { get; set; } = LlmProviderKind.OpenAiCompatible;
    public string BaseUrl { get; set; } = "http://127.0.0.1:1234/v1";
    public string EncryptedApiKey { get; set; } = string.Empty;
    public bool HasApiKey => !string.IsNullOrWhiteSpace(EncryptedApiKey);
    public bool IsLocal { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
    public string DefaultModel { get; set; } = string.Empty;
    public List<LlmModelInfo> Models { get; set; } = new();
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class LlmModelInfo
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public int ContextWindow { get; set; } = 32768;
    public int MaxOutputTokens { get; set; } = 4096;
    public double DefaultTemperature { get; set; } = 0.2;
    public bool SupportsTools { get; set; } = true;
    public bool SupportsStreaming { get; set; } = true;
    public bool SupportsVision { get; set; } = false;
}

public sealed class ModeProfile
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public AgentModeType ModeType { get; set; }
    public ToolPermissionFlags Permissions { get; set; }
    public string SystemPrompt { get; set; } = string.Empty;
    public string? PreferredProviderId { get; set; }
    public string? PreferredModelId { get; set; }
    public bool IsBuiltIn { get; set; } = true;
    public string Shortcut { get; set; } = string.Empty;
}

public sealed class ChatSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "New Chat";
    public string WorkspacePath { get; set; } = string.Empty;
    public string ActiveModeId { get; set; } = "agent";
    public string? ProviderId { get; set; }
    public string? ModelId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<ChatMessage> Messages { get; set; } = new();
}

public sealed class ChatMessage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SessionId { get; set; } = string.Empty;
    public string Role { get; set; } = "user"; // user, assistant, system, tool
    public string Content { get; set; } = string.Empty;
    public string? ReasoningContent { get; set; }
    public string ModeId { get; set; } = "agent";
    public string? ModelId { get; set; }
    public List<ToolExecutionRecord> ToolCalls { get; set; } = new();
    public List<PendingDiffChange> CreatedDiffs { get; set; } = new();
    public List<string> ContextReferences { get; set; } = new();
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int DurationSeconds { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ToolExecutionRecord
{
    public string CallId { get; set; } = Guid.NewGuid().ToString("N");
    public string ToolName { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = "{}";
    public string ResultContent { get; set; } = string.Empty;
    public bool Allowed { get; set; } = true;
    public bool Success { get; set; } = true;
    public long DurationMs { get; set; }
}

public sealed class PendingDiffChange
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? SessionId { get; set; }
    public string WorkspacePath { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public bool IsNewFile { get; set; }
    public string OriginalContent { get; set; } = string.Empty;
    public string ProposedContent { get; set; } = string.Empty;
    public string OriginalSha256 { get; set; } = string.Empty;
    public string ProposedSha256 { get; set; } = string.Empty;
    public string UnifiedDiff { get; set; } = string.Empty;
    public int AddedLines { get; set; }
    public int RemovedLines { get; set; }
    public DiffReviewStatus Status { get; set; } = DiffReviewStatus.Pending;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AgentJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? ParentJobId { get; set; }
    public string? SessionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string TaskPrompt { get; set; } = string.Empty;
    public string ModeId { get; set; } = "agent";
    public string ModelId { get; set; } = string.Empty;
    public AgentTaskStatus Status { get; set; } = AgentTaskStatus.Pending;
    public string ResultSummary { get; set; } = string.Empty;
    public List<string> Logs { get; set; } = new();
    public List<string> ModifiedFiles { get; set; } = new();
    public int TotalTokens { get; set; }
    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
}

public sealed class AppSettings
{
    public string ActiveWorkspacePath { get; set; } = string.Empty;
    public string DefaultProviderId { get; set; } = "local-lmstudio";
    public string DefaultModelId { get; set; } = "google/gemma-4-12b-qat";
    public string DefaultModeId { get; set; } = "agent";
    public string Theme { get; set; } = "dark"; // dark | light
    public string WindowLayout { get; set; } = "editor"; // editor | agent
    public string ConversationDensity { get; set; } = "detailed"; // detailed | compact
    public bool ShowStatusBar { get; set; } = true;
    public string ReviewControlLocation { get; set; } = "breadcrumb";
    public bool AutoHideEditorWhenEmpty { get; set; } = false;
    public bool AllowAgentFileWrite { get; set; } = true;
    public bool AllowAgentTerminal { get; set; } = true;
    public string TerminalApprovalPolicy { get; set; } = "ask"; // "ask" | "auto_build" | "auto_all"
    public bool RequireApprovalForMutatingCommands { get; set; } = true;
    public List<string> CommandAllowlist { get; set; } = new();
    public bool ApplyChangesImmediatelyWithCheckpoint { get; set; } = true;
    public int MaxToolIterations { get; set; } = 10;
    public int MaxParallelSubAgents { get; set; } = 3;
    public int AgentTimeoutSeconds { get; set; } = 180;
    public double DefaultTemperature { get; set; } = 0.2;
    public int DefaultMaxTokens { get; set; } = 8192;
    public List<string> CommandDenylist { get; set; } = new()
    {
        "format ", "shutdown", "del /s /q c:\\", "rm -rf /", "diskpart"
    };
    public List<string> IgnoredDirectories { get; set; } = new()
    {
        ".git", "node_modules", "bin", "obj", ".vs", "dist", ".escode"
    };
}

public sealed class CustomRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Scope { get; set; } = "global"; // global | project | glob
    public string? GlobPattern { get; set; }
    public string Content { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}

public sealed class AgentSkill
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SlashCommand { get; set; } = string.Empty; // e.g., "solid-api", "unit-test", "code-review"
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string InstructionsMarkdown { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}

public sealed class McpServerConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Transport { get; set; } = "stdio"; // stdio | http
    public string CommandOrUrl { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}

public sealed class AuditLogEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Category { get; set; } = string.Empty; // ToolBroker, DiffReview, Git, Terminal, Security
    public string Action { get; set; } = string.Empty;
    public string ModeId { get; set; } = string.Empty;
    public bool Allowed { get; set; }
    public string Details { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}
