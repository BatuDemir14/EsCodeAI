namespace EsCode.Api.Contracts;

/// <summary>Turns one hook (by key) on or off.</summary>
public sealed record HookEnabledDto(string Key, bool Enabled);
