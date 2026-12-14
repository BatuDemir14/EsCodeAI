namespace EsCode.Infrastructure.LanguageServers;

/// <summary>The servers of the first version (issue #17): TypeScript/JavaScript and C#.</summary>
public static class LanguageServerCatalog
{
    public static LanguageServerDefinition TypeScript { get; } = new(
        "typescript",
        "TypeScript/JavaScript",
        "typescript-language-server",
        ["--stdio"],
        new Dictionary<string, string>
        {
            [".ts"] = "typescript",
            [".mts"] = "typescript",
            [".cts"] = "typescript",
            [".tsx"] = "typescriptreact",
            [".js"] = "javascript",
            [".mjs"] = "javascript",
            [".cjs"] = "javascript",
            [".jsx"] = "javascriptreact"
        },
        "npx tsc --noEmit",
        "npm install -g typescript-language-server typescript@5",
        TypeScriptServerLocator.InitializationOptions);

    public static LanguageServerDefinition CSharp { get; } = new(
        "csharp",
        "C#",
        "csharp-ls",
        [],
        new Dictionary<string, string> { [".cs"] = "csharp" },
        "dotnet build",
        "dotnet tool install --global csharp-ls");

    public static IReadOnlyList<LanguageServerDefinition> Defaults { get; } = [TypeScript, CSharp];
}
