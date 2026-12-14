using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record LlmChatMessage(
    string Role,
    string Content,
    string? ToolCallId = null,
    string? Name = null,
    List<LlmToolCall>? ToolCalls = null,
    // Providers with explicit prompt caching may end a cache prefix after this message.
    bool CacheBreakpoint = false,
    // For a system message: the first N characters never change between turns; the rest is per-turn text.
    int? CacheablePrefixLength = null);
