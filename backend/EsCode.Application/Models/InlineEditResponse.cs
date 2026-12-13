using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record InlineEditResponse(
    bool Success,
    string ReplacementCode,
    string Explanation,
    string? Error = null);
