namespace EsCode.Api.Contracts;

/// <summary>One <c>hooks.json</c>: its source (user / workspace), whether it is approved, and its hooks.</summary>
public sealed record HookFileDto(
    string Source,
    string? RootPath,
    string FilePath,
    string Fingerprint,
    bool Approved,
    IReadOnlyList<HookDto> Hooks);
