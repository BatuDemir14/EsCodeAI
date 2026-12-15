namespace EsCode.Benchmarks.Verification;

/// <summary>A language toolchain found on this machine.</summary>
/// <param name="Name">The name tasks use: <c>node</c> or <c>python</c>.</param>
/// <param name="Command">The executable name that started successfully, e.g. <c>python3</c>.</param>
public sealed record Toolchain(string Name, string Command, string Version);
