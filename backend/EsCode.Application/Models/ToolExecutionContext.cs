using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record ToolExecutionContext(
    string WorkspacePath,
    ModeProfile ActiveMode,
    AppSettings Settings,
    string? SessionId = null);
