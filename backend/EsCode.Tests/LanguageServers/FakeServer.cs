using EsCode.Infrastructure.LanguageServers;

namespace EsCode.Tests.LanguageServers;

/// <summary>Definitions that start the fake language server (EsCode.Tests.FakeLanguageServer) through the dotnet host.</summary>
public static class FakeServer
{
    public static string DllPath => Path.Combine(AppContext.BaseDirectory, "EsCode.Tests.FakeLanguageServer.dll");

    /// <summary>The dotnet host running the tests (falls back to DOTNET_ROOT, then PATH).</summary>
    public static string DotnetHost
    {
        get
        {
            var current = Environment.ProcessPath;
            if (current is not null && Path.GetFileNameWithoutExtension(current).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            {
                return current;
            }
            var hostPath = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (!string.IsNullOrEmpty(hostPath) && File.Exists(hostPath)) return hostPath;
            var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            var name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
            if (!string.IsNullOrEmpty(root) && File.Exists(Path.Combine(root, name))) return Path.Combine(root, name);
            return ExecutableLocator.Find("dotnet") ?? "dotnet";
        }
    }

    /// <summary>A TypeScript-like server (handles .ts/.js) backed by the fake.</summary>
    public static LanguageServerDefinition TypeScript(params string[] flags) => Definition("typescript", ".ts", "npx tsc --noEmit", flags);

    public static LanguageServerDefinition CSharp(params string[] flags) => Definition("csharp", ".cs", "dotnet build", flags);

    private static LanguageServerDefinition Definition(string language, string extension, string check, string[] flags) => new(
        language,
        "Fake " + language,
        DotnetHost,
        [DllPath, .. flags],
        new Dictionary<string, string> { [extension] = language },
        check,
        "install the fake");

    public static LanguageServerOptions Options(params LanguageServerDefinition[] servers) => new()
    {
        Servers = servers,
        RestartDelay = TimeSpan.FromMilliseconds(50),
        InitializeTimeout = TimeSpan.FromSeconds(30),
        ExtraSearchDirectories = []
    };
}
