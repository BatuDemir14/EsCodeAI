using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Interfaces;

public interface ISecretProtector
{
    string Protect(string plainText);
    string Unprotect(string cipherText);
    string Mask(string plainText);
}

public interface ISettingsService
{
    Task<AppSettings> GetSettingsAsync(CancellationToken ct = default);
    Task<AppSettings> SaveSettingsAsync(AppSettings settings, CancellationToken ct = default);
    Task<List<LlmProviderConfig>> GetProvidersAsync(CancellationToken ct = default);
    Task<LlmProviderConfig?> GetProviderAsync(string providerId, CancellationToken ct = default);
    Task<LlmProviderConfig> SaveProviderAsync(LlmProviderConfig provider, string? rawApiKey, CancellationToken ct = default);
    Task DeleteProviderAsync(string providerId, CancellationToken ct = default);
    Task<string> GetDecryptedApiKeyAsync(string providerId, CancellationToken ct = default);
}

public interface IModePolicyService
{
    Task<List<ModeProfile>> GetAllModesAsync(CancellationToken ct = default);
    Task<ModeProfile> GetModeAsync(string modeId, CancellationToken ct = default);
    Task<ModeProfile> SaveCustomModeAsync(ModeProfile profile, CancellationToken ct = default);
    Task DeleteCustomModeAsync(string modeId, CancellationToken ct = default);
    bool IsPermissionGranted(ModeProfile mode, ToolPermissionFlags requiredPermission, AppSettings settings);
}

public interface ILlmClient
{
    LlmProviderKind SupportedKind { get; }
    IAsyncEnumerable<LlmStreamChunk> StreamChatAsync(LlmCompletionRequest request, CancellationToken ct = default);
    Task<List<LlmModelInfo>> DiscoverModelsAsync(LlmProviderConfig provider, string apiKey, CancellationToken ct = default);
    Task<(bool Success, string Message, long LatencyMs)> TestConnectionAsync(LlmProviderConfig provider, string apiKey, string? modelId, CancellationToken ct = default);
}

public interface ILlmClientFactory
{
    ILlmClient CreateClient(LlmProviderKind kind);
}

public interface IToolHandler
{
    string Name { get; }
    string Description { get; }
    ToolPermissionFlags RequiredPermissions { get; }
    object ParametersSchema { get; }
    bool IsConcurrencySafe =>
        !RequiredPermissions.HasFlag(ToolPermissionFlags.WriteFiles) &&
        !RequiredPermissions.HasFlag(ToolPermissionFlags.RunMutatingTerminal) &&
        !RequiredPermissions.HasFlag(ToolPermissionFlags.RunReadOnlyTerminal) &&
        !RequiredPermissions.HasFlag(ToolPermissionFlags.GitWrite);
    Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default);
}

public interface IToolBroker
{
    IReadOnlyList<LlmToolDefinition> GetPermittedTools(ModeProfile mode, AppSettings settings);
    bool IsToolConcurrencySafe(string toolName);
    Task<ToolExecutionRecord> ExecuteToolAsync(LlmToolCall call, ToolExecutionContext context, CancellationToken ct = default);
}

public sealed record VerificationResult(
    bool Executed,
    bool Passed,
    string CheckerName,
    string Summary,
    long DurationMs);

public interface ICodeVerificationService
{
    Task<VerificationResult> VerifyChangesAsync(
        string workspaceRoot,
        IReadOnlyList<PendingDiffChange> changes,
        AppSettings settings,
        string? sessionId = null,
        CancellationToken ct = default);
}

public interface IWorkspaceService
{
    string ValidateAndResolvePath(string workspaceRoot, string relativeOrFullPath);
    Task<WorkspaceNode> GetWorkspaceTreeAsync(string workspaceRoot, CancellationToken ct = default);
    Task<string> ReadFileAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task WriteFileDirectAsync(string workspaceRoot, string relativePath, string content, CancellationToken ct = default);
    Task CreateDirectoryAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task DeletePathAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task RenamePathAsync(string workspaceRoot, string oldRelativePath, string newRelativePath, CancellationToken ct = default);
    Task<List<CodeSearchHit>> SearchInWorkspaceAsync(string workspaceRoot, string query, int maxResults = 60, CancellationToken ct = default);
    Task<List<CodeSearchHit>> SearchManyInWorkspaceAsync(string workspaceRoot, IReadOnlyList<string> queries, int maxResults = 30, CancellationToken ct = default);
    string ComputeSha256(string content);
}

public interface IContextEngine
{
    Task<(string EnrichedContextBlock, List<string> ResolvedRefs)> BuildContextAsync(
        string workspaceRoot,
        string userPrompt,
        string? activeFilePath,
        string? activeFileContent,
        string? selectedCode,
        List<string>? attachedFiles,
        int maxContextTokens = 12000,
        CancellationToken ct = default);
    int EstimateTokens(string text);
    string TruncateToTokenBudget(string text, int maxTokens);
}

public interface IDiffReviewService
{
    Task<PendingDiffChange> ProposeFileChangeAsync(
        string workspaceRoot,
        string relativePath,
        string newContent,
        bool applyToDiskWithCheckpoint,
        string? sessionId = null,
        CancellationToken ct = default);
    Task<List<PendingDiffChange>> GetDiffsAsync(string? workspaceRoot = null, DiffReviewStatus? status = null, CancellationToken ct = default);
    Task<PendingDiffChange> AcceptDiffAsync(string diffId, CancellationToken ct = default);
    Task<PendingDiffChange> RejectDiffAsync(string diffId, CancellationToken ct = default);
    Task<int> AcceptAllAsync(string workspaceRoot, CancellationToken ct = default);
    Task<int> RejectAllAsync(string workspaceRoot, CancellationToken ct = default);
    string GenerateUnifiedDiff(string relativePath, string originalContent, string newContent, out int added, out int removed);
}

public interface IGitService
{
    Task<GitStatusSummary> GetStatusAsync(string workspaceRoot, CancellationToken ct = default);
    Task<string> GetDiffAsync(string workspaceRoot, string? relativePath = null, bool staged = false, CancellationToken ct = default);
    Task StageAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task StageAllAsync(string workspaceRoot, CancellationToken ct = default);
    Task UnstageAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task DiscardChangesAsync(string workspaceRoot, string relativePath, CancellationToken ct = default);
    Task<(bool Success, string Output)> CommitAsync(string workspaceRoot, string message, CancellationToken ct = default);
    Task<(bool Success, string Output)> CheckoutBranchAsync(string workspaceRoot, string branchName, bool createNew, CancellationToken ct = default);
    Task<(bool Success, string Output)> PushAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> PullAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> FetchAsync(string workspaceRoot, CancellationToken ct = default);
    Task<string> GetRemoteUrlAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> SetRemoteAsync(string workspaceRoot, string remoteUrl, CancellationToken ct = default);
    Task<(bool Success, string Output)> StashAsync(string workspaceRoot, string? message = null, CancellationToken ct = default);
    Task<(bool Success, string Output)> StashPopAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> InitRepoAsync(string workspaceRoot, CancellationToken ct = default);
    Task<(bool Success, string Output)> CreateWorktreeAsync(string workspaceRoot, string worktreePath, string branchName, CancellationToken ct = default);
    Task<(bool Success, string Output)> RemoveWorktreeAsync(string workspaceRoot, string worktreePath, CancellationToken ct = default);
}

public interface ITerminalService
{
    bool IsReadOnlyCommand(string commandLine);
    bool IsSafeBuildOrCheckCommand(string commandLine);
    bool IsLongRunningDevServerCommand(string commandLine);
    bool IsDeniedCommand(string commandLine, AppSettings settings);
    Task<TerminalCommandResult> RunCommandAsync(string workspaceRoot, string commandLine, int timeoutSeconds = 60, CancellationToken ct = default);
}

public interface ITerminalApprovalService
{
    bool RequiresApproval(string commandLine, AppSettings settings);
    IDisposable RegisterSessionListener(string sessionId, Action<PendingTerminalApprovalDto> onApprovalRequested);
    Task<TerminalApprovalDecision> RequestApprovalAsync(
        string? sessionId,
        string workingDirectory,
        string commandLine,
        string reason,
        CancellationToken ct = default);
    bool ResolveApproval(string approvalId, TerminalApprovalDecision decision);
}

public interface IAgentJobRepository
{
    List<AgentJob> LoadRecentJobs(int limit = 50);
    void UpsertJob(AgentJob job);
}

public interface IChatRepository
{
    Task<List<ChatSession>> GetSessionsAsync(string? workspacePath = null, CancellationToken ct = default);
    Task<ChatSession?> GetSessionAsync(string sessionId, CancellationToken ct = default);
    Task<ChatSession> CreateOrUpdateSessionAsync(ChatSession session, CancellationToken ct = default);
    Task AppendMessageAsync(ChatMessage message, CancellationToken ct = default);
    Task DeleteSessionAsync(string sessionId, CancellationToken ct = default);
}

public interface IAuditRepository
{
    Task LogAsync(AuditLogEntry entry, CancellationToken ct = default);
    Task<List<AuditLogEntry>> GetRecentLogsAsync(int limit = 100, CancellationToken ct = default);
}

public interface IRulesSkillsService
{
    Task<List<CustomRule>> GetRulesAsync(CancellationToken ct = default);
    Task<CustomRule> SaveRuleAsync(CustomRule rule, CancellationToken ct = default);
    Task DeleteRuleAsync(string id, CancellationToken ct = default);

    Task<List<AgentSkill>> GetSkillsAsync(string? workspaceRoot = null, CancellationToken ct = default);
    Task<AgentSkill> SaveSkillAsync(AgentSkill skill, CancellationToken ct = default);
    Task DeleteSkillAsync(string id, CancellationToken ct = default);

    Task<List<McpServerConfig>> GetMcpServersAsync(CancellationToken ct = default);
    Task<McpServerConfig> SaveMcpServerAsync(McpServerConfig server, CancellationToken ct = default);
    Task DeleteMcpServerAsync(string id, CancellationToken ct = default);
}

public interface IMultiAgentManager
{
    IReadOnlyList<AgentJob> GetJobs();
    AgentJob CreateJob(string name, string role, string prompt, string modeId, string modelId, string? sessionId = null, string? parentJobId = null);
    void UpdateJob(string jobId, Action<AgentJob> mutator);
    bool CancelJob(string jobId);
    CancellationToken GetJobToken(string jobId, CancellationToken linkedToken);
}

public interface IAgentOrchestrator
{
    IAsyncEnumerable<AgentStreamEvent> RunChatTurnAsync(ChatTurnRequest request, CancellationToken ct = default);
    Task<InlineEditResponse> RunInlineEditAsync(InlineEditRequest request, CancellationToken ct = default);
    Task<string> GenerateCommitMessageAsync(string workspaceRoot, string? providerId = null, string? modelId = null, CancellationToken ct = default);
}
