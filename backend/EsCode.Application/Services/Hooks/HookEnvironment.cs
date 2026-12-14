using System.Collections;
using EsCode.Application.Models;

namespace EsCode.Application.Services.Hooks;

/// <summary>
/// Builds the complete environment of a hook process; nothing else is inherited. A user hook gets the
/// application's environment without anything that looks like a secret (<see cref="IsSecretName"/>) and without
/// <c>ESCODE_*</c>. A project hook gets only the few variables a program needs to start
/// (<see cref="WorkspacePassThrough"/>). Then the hook's own <c>env</c> and the <c>ESCODE_*</c> values of the event
/// are added, the latter last so a definition cannot replace them.
/// </summary>
public static class HookEnvironment
{
    /// <summary>Copied from the application's environment for a project hook; everything else is dropped.</summary>
    public static readonly IReadOnlyList<string> WorkspacePassThrough =
    [
        "PATH", "PATHEXT", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "TMPDIR", "TEMP", "TMP", "SystemRoot",
        "SystemDrive", "windir", "ComSpec", "LANG", "LC_ALL", "TERM", "USER", "USERNAME", "LOGNAME",
        "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE"
    ];

    private static readonly string[] SecretFragments =
    [
        "API_KEY", "APIKEY", "TOKEN", "SECRET", "PASSWORD", "PASSWD", "CREDENTIAL", "PRIVATE_KEY", "ACCESS_KEY",
        "AUTH", "SESSION_KEY", "CONNECTION_STRING", "COOKIE"
    ];

    private static readonly string[] ProviderPrefixes =
    [
        "OPENAI", "ANTHROPIC", "AZURE_OPENAI", "GEMINI", "GOOGLE_API", "GROQ", "MISTRAL", "OPENROUTER", "DEEPSEEK",
        "XAI_", "COHERE", "TOGETHER", "PERPLEXITY", "HF_", "HUGGING", "FIREWORKS", "LMSTUDIO", "CLAUDE"
    ];

    /// <summary>True for a name that may carry a credential: dropped from a user hook's inherited environment.</summary>
    public static bool IsSecretName(string name)
    {
        var upper = name.ToUpperInvariant();
        return upper.StartsWith("ESCODE_", StringComparison.Ordinal) ||
               upper.EndsWith("_KEY", StringComparison.Ordinal) ||
               upper.EndsWith("_PAT", StringComparison.Ordinal) ||
               SecretFragments.Any(f => upper.Contains(f, StringComparison.Ordinal)) ||
               ProviderPrefixes.Any(p => upper.StartsWith(p, StringComparison.Ordinal));
    }

    public static Dictionary<string, string> Build(
        HookDefinition hook,
        IDictionary parentEnvironment,
        IReadOnlyDictionary<string, string> eventValues)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var result = new Dictionary<string, string>(comparer);
        bool isWorkspace = hook.Source == HookSources.Workspace;

        foreach (DictionaryEntry entry in parentEnvironment)
        {
            if (entry.Key is not string name || entry.Value is not string value) continue;
            bool keep = isWorkspace
                ? WorkspacePassThrough.Contains(name, StringComparer.OrdinalIgnoreCase)
                : !IsSecretName(name);
            if (keep) result[name] = value;
        }

        foreach (var (name, value) in hook.Env)
        {
            // Validated when the file was parsed; checked again so no other path can widen it.
            if (HookEnvNames.Validate(name, value, isWorkspace) is null) result[name] = value;
        }

        foreach (var (name, value) in eventValues)
        {
            result[name] = value;
        }
        return result;
    }
}
