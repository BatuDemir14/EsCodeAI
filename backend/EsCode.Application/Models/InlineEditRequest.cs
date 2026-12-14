using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Domain.Models;

namespace EsCode.Application.Models;

public sealed record InlineEditRequest(
    string WorkspacePath,
    string RelativeFilePath,
    string SelectedCode,
    string FullFileContent,
    string Instruction,
    string? ProviderId = null,
    string? ModelId = null);
