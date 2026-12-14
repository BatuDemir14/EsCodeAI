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
    ThinkingLevel Thinking = ThinkingLevel.Off);
