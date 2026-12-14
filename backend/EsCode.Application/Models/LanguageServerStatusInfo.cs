namespace EsCode.Application.Models;

/// <summary>State of the language server of one language for one workspace root.</summary>
/// <param name="Language">Language id (<c>typescript</c>, <c>csharp</c>).</param>
/// <param name="State">One of <see cref="LanguageServerStates"/>.</param>
/// <param name="Command">Executable the server is started with.</param>
/// <param name="InstallHint">Command that installs the server, when it is not installed.</param>
/// <param name="Message">Why the server is in this state (approval needed, last failure), if anything.</param>
/// <param name="ProcessId">Process id while it runs (diagnostics and tests; not shown).</param>
public sealed record LanguageServerStatusInfo(
    string Language,
    string DisplayName,
    string State,
    string Command,
    string? InstallHint = null,
    string? Message = null,
    int? ProcessId = null);
