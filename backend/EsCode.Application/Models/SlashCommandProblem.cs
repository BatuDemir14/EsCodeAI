namespace EsCode.Application.Models;

/// <summary>A command file that was skipped, and why (shown in the command menu; never contains file content).</summary>
public sealed record SlashCommandProblem(string Source, string File, string Message);
