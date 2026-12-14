using EsCode.Application.Models;

namespace EsCode.Api.Contracts;

/// <summary>Code index state of one workspace root. <c>RootId</c> is empty for a plain folder path.</summary>
public sealed record IndexRootStatusDto(
    string RootId,
    string RootName,
    string RootPath,
    bool Exists,
    string State,
    int FileCount,
    int SymbolCount,
    int EdgeCount,
    DateTime? LastUpdatedUtc,
    int ProgressProcessed,
    int ProgressTotal,
    string? Error,
    string? Warning,
    CodeIndexRunResult? LastRun);
