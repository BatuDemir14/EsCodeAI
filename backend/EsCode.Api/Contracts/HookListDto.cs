using EsCode.Application.Models;

namespace EsCode.Api.Contracts;

/// <summary>Response of <c>GET /api/hooks</c>: the loaded hook files and the entries that were skipped.</summary>
public sealed record HookListDto(IReadOnlyList<HookFileDto> Files, IReadOnlyList<HookProblem> Problems);
