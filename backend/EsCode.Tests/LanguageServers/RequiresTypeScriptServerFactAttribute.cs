using EsCode.Infrastructure.LanguageServers;

namespace EsCode.Tests.LanguageServers;

/// <summary>
/// Skipped, with the reason shown, unless typescript-language-server and a TypeScript with <c>tsserver.js</c>
/// (TypeScript 5; TypeScript 7 has none) are installed globally. CI installs both in the backend job.
/// </summary>
public sealed class RequiresTypeScriptServerFactAttribute : FactAttribute
{
    public RequiresTypeScriptServerFactAttribute()
    {
        var server = ExecutableLocator.Find(LanguageServerCatalog.TypeScript.Command);
        if (server is null)
        {
            Skip = $"typescript-language-server is not installed (install with: {LanguageServerCatalog.TypeScript.InstallHint}); CI installs it.";
        }
        else if (TypeScriptServerLocator.FindGlobalTsserver(server) is null)
        {
            Skip = $"No global TypeScript with tsserver.js next to '{server}' (install with: {LanguageServerCatalog.TypeScript.InstallHint}); CI installs it.";
        }
    }
}
