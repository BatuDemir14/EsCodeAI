namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// typescript-language-server needs a TypeScript installation. It uses the workspace's own
/// <c>node_modules/typescript</c> when there is one; otherwise this finds the TypeScript installed globally next to
/// the server (<c>npm install -g typescript-language-server typescript</c>) and passes its <c>tsserver.js</c> as the
/// <c>tsserver.path</c> initialization option.
/// </summary>
public static class TypeScriptServerLocator
{
    public static object? InitializationOptions(string rootPath, string executable)
    {
        if (File.Exists(Path.Combine(rootPath, "node_modules", "typescript", "lib", "tsserver.js"))) return null;
        var tsserver = FindGlobalTsserver(executable);
        return tsserver is null ? null : new { tsserver = new { path = tsserver } };
    }

    public static string? FindGlobalTsserver(string executable)
    {
        var resolved = RootRelativePaths.Resolve(executable);
        var candidates = new List<string>();
        // POSIX: <prefix>/bin/typescript-language-server -> <prefix>/lib/node_modules/typescript-language-server/lib/cli.mjs
        if (Path.GetDirectoryName(resolved) is { } libDir && Path.GetDirectoryName(Path.GetDirectoryName(libDir)) is { } nodeModules)
        {
            candidates.Add(Path.Combine(nodeModules, "typescript", "lib", "tsserver.js"));
        }
        if (Path.GetDirectoryName(executable) is { } binDir)
        {
            // Windows: %APPDATA%\npm\typescript-language-server.cmd next to %APPDATA%\npm\node_modules
            candidates.Add(Path.Combine(binDir, "node_modules", "typescript", "lib", "tsserver.js"));
            candidates.Add(Path.Combine(binDir, "..", "lib", "node_modules", "typescript", "lib", "tsserver.js"));
        }
        return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    }
}
