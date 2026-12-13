using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record LlmToolCall(
    string Id,
    string Name,
    string ArgumentsJson);
