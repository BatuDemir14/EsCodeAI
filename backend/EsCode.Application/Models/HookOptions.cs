namespace EsCode.Application.Models;

/// <summary>Whether hooks run in this host at all. The benchmark host turns them off.</summary>
public sealed record HookOptions(bool Enabled)
{
    public static HookOptions Default { get; } = new(true);
    public static HookOptions Disabled { get; } = new(false);
}
