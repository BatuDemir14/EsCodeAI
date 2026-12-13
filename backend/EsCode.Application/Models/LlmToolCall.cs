using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

/// <param name="ProviderExtraJson">
/// Raw JSON of provider-specific data attached to the call (the OpenAI-compatible <c>extra_content</c> object,
/// e.g. Gemini's thought signature). It must be sent back unchanged with the call in the next request.
/// </param>
public sealed record LlmToolCall(
    string Id,
    string Name,
    string ArgumentsJson,
    string? ProviderExtraJson = null);
