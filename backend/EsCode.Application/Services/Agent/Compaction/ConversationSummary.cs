namespace EsCode.Application.Services.Agent.Compaction;

/// <summary>Text of a model-written summary and what the call that produced it used.</summary>
public sealed record ConversationSummary(
    string Text,
    int PromptTokens,
    int CompletionTokens,
    int CacheReadTokens,
    int CacheCreationTokens);
