using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record LlmCompletionRequest(
    LlmProviderConfig Provider,
    string ApiKeyPlaintext,
    string ModelId,
    List<LlmChatMessage> Messages,
    List<LlmToolDefinition>? Tools,
    double Temperature = 0.2,
    int MaxTokens = 4096,
    ThinkingLevel Thinking = ThinkingLevel.Off,
    // Longest wait for the first byte of the answer; null uses the client's default.
    TimeSpan? FirstByteTimeout = null,
    // Ask for a JSON object answer where the endpoint supports it (OpenAI-compatible `response_format`); ignored elsewhere.
    bool JsonResponse = false);
