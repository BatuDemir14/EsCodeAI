using EsCode.Domain.Models;

namespace EsCode.Api.Contracts;

/// <summary>One hook as the settings list and the approval dialog show it: the exact definition, nothing summarised.</summary>
public sealed record HookDto(
    string Key,
    string Event,
    string? Matcher,
    string Command,
    IReadOnlyList<string>? Args,
    bool Shell,
    string? Cwd,
    IReadOnlyDictionary<string, string> Env,
    int TimeoutSeconds,
    bool Enabled,
    HookRunInfo? LastRun);
