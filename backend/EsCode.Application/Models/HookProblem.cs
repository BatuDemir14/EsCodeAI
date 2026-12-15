namespace EsCode.Application.Models;

/// <summary>A hook file or entry that was not loaded, and why (Turkish, shown in the hook list).</summary>
public sealed record HookProblem(string Source, string File, string Message);
