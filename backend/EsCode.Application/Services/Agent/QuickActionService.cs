using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;

namespace EsCode.Application.Services.Agent;

/// <summary>Single-shot model helpers outside the chat loop: inline edit (Ctrl+K) and commit message generation.</summary>
public sealed class QuickActionService
{
    private readonly ISettingsService _settingsService;
    private readonly IProviderModelResolver _providerModelResolver;
    private readonly ILlmClientFactory _llmClientFactory;
    private readonly IGitService _gitService;
    private readonly IContextEngine _contextEngine;
    private readonly IToolCallParser _toolCallParser;

    public QuickActionService(
        ISettingsService settingsService,
        IProviderModelResolver providerModelResolver,
        ILlmClientFactory llmClientFactory,
        IGitService gitService,
        IContextEngine contextEngine,
        IToolCallParser toolCallParser)
    {
        _settingsService = settingsService;
        _providerModelResolver = providerModelResolver;
        _llmClientFactory = llmClientFactory;
        _gitService = gitService;
        _contextEngine = contextEngine;
        _toolCallParser = toolCallParser;
    }

    public async Task<InlineEditResponse> RunInlineEditAsync(InlineEditRequest request, CancellationToken ct = default)
    {
        try
        {
            var settings = await _settingsService.GetSettingsAsync(ct);
            var (provider, apiKey, modelId) = await _providerModelResolver.ResolveAsync(
                request.ProviderId, request.ModelId, settings, ct);
            var client = _llmClientFactory.CreateClient(provider.Kind);

            var messages = new List<LlmChatMessage>
            {
                new("system", """
You are EsCode Inline Code Editor (Ctrl+K).
Transform ONLY the selected code snippet according to the user's instruction while preserving indentation and compatibility with the surrounding file.
Return ONLY the replacement code inside a single triple-backtick code block, followed optionally by a one-sentence explanation after the closing fence.
"""),
                new("user", $"""
File: {request.RelativeFilePath}

Selected Code to Replace:
```
{request.SelectedCode}
```

Instruction:
{request.Instruction}
""")
            };

            var sb = new StringBuilder();
            var completionReq = new LlmCompletionRequest(provider, apiKey, modelId, messages, null, 0.15, 2048);
            await foreach (var chunk in client.StreamChatAsync(completionReq, ct))
            {
                if (!string.IsNullOrEmpty(chunk.ContentDelta))
                {
                    sb.Append(chunk.ContentDelta);
                }
            }

            var raw = sb.ToString().Trim();
            var (code, explanation) = _toolCallParser.ExtractCodeBlock(raw);
            return new InlineEditResponse(true, code, explanation);
        }
        catch (Exception ex)
        {
            return new InlineEditResponse(false, request.SelectedCode, string.Empty, ex.Message);
        }
    }

    public async Task<string> GenerateCommitMessageAsync(
        string workspaceRoot,
        string? providerId = null,
        string? modelId = null,
        CancellationToken ct = default)
    {
        var diff = await _gitService.GetDiffAsync(workspaceRoot, null, staged: true, ct);
        if (string.IsNullOrWhiteSpace(diff))
        {
            diff = await _gitService.GetDiffAsync(workspaceRoot, null, staged: false, ct);
        }
        if (string.IsNullOrWhiteSpace(diff))
        {
            var status = await _gitService.GetStatusAsync(workspaceRoot, ct);
            diff = "Changed files:\n" + string.Join("\n", status.Changes.Select(c => $"{c.DisplayStatus} {c.RelativePath}"));
        }
        diff = _contextEngine.TruncateToTokenBudget(diff, 1800);

        var settings = await _settingsService.GetSettingsAsync(ct);
        var (provider, apiKey, resolvedModel) = await _providerModelResolver.ResolveAsync(providerId, modelId, settings, ct);
        var client = _llmClientFactory.CreateClient(provider.Kind);

        var messages = new List<LlmChatMessage>
        {
            new("system", "Write a concise Conventional Commits git commit message (e.g. 'feat(api): add diff review endpoint') summarizing the changes. Output ONLY the commit message text without quotes or markdown fences."),
            new("user", diff)
        };

        var sb = new StringBuilder();
        await foreach (var chunk in client.StreamChatAsync(
            new LlmCompletionRequest(provider, apiKey, resolvedModel, messages, null, 0.2, 256), ct))
        {
            if (!string.IsNullOrEmpty(chunk.ContentDelta))
            {
                sb.Append(chunk.ContentDelta);
            }
        }

        var result = sb.ToString().Trim().Trim('`', '"', '\'');
        return string.IsNullOrWhiteSpace(result) ? "chore: update workspace files" : result;
    }
}
