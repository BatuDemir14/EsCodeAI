namespace EsCode.Infrastructure.LanguageServers;

/// <summary>How to start the language server of one language and which files it handles.</summary>
/// <param name="Language">Id used in the API (<c>typescript</c>, <c>csharp</c>).</param>
/// <param name="Command">Executable name looked up on PATH (and well-known tool folders), or an absolute path.</param>
/// <param name="Arguments">Fixed arguments; never built from user or model input.</param>
/// <param name="LanguageIds">File extension (with dot, lower case) → LSP language id.</param>
/// <param name="EquivalentCheckCommand">
/// The terminal command whose approval stands for starting this server: both run project-controlled code
/// (tsserver plugins and the workspace's TypeScript; MSBuild targets of the project), so the server starts
/// without asking only when the approval policy would run this command without asking.
/// </param>
/// <param name="InitializationOptions">Builds the <c>initializationOptions</c> of <c>initialize</c> from the root and the resolved executable.</param>
public sealed record LanguageServerDefinition(
    string Language,
    string DisplayName,
    string Command,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string> LanguageIds,
    string EquivalentCheckCommand,
    string InstallHint,
    Func<string, string, object?>? InitializationOptions = null);
