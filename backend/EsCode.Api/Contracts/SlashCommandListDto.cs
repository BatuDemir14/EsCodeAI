using EsCode.Application.Models;

namespace EsCode.Api.Contracts;

/// <summary>Response of <c>GET /api/commands</c>: the prompt commands and the command files that were skipped.</summary>
public sealed record SlashCommandListDto(
    IReadOnlyList<SlashCommandDto> Commands,
    IReadOnlyList<SlashCommandProblem> Problems);
