using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EsCode.Application.Models;

namespace EsCode.Application.Services.Hooks;

/// <summary>
/// Parses a <c>hooks.json</c> file:
/// <c>{ "hooks": { "PostToolUse": [ { "matcher": "write_file|edit_file", "command": "npx prettier --write $ESCODE_FILE_PATH", "timeoutSeconds": 30 } ] } }</c>.
/// Optional per hook: <c>args</c> (array of strings; then <c>command</c> is the program), <c>cwd</c> (relative
/// to the workspace root), <c>env</c> (object of strings, see <see cref="HookEnvNames"/>) and, in the user's own
/// file only, <c>shell</c> (true runs the command through the platform shell). An entry that fails validation is
/// skipped and reported; the rest of the file still loads.
/// </summary>
public static class HookConfigParser
{
    public const int MaxHooksPerFile = 50;
    public const int MaxCommandChars = 1000;
    public const int MaxArgs = 50;
    public const int DefaultTimeoutSeconds = 30;
    public const int MaxTimeoutSeconds = 600;

    private static readonly JsonDocumentOptions Options = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 16,
        AllowDuplicateProperties = false
    };

    public static (List<HookDefinition> Hooks, List<HookProblem> Problems) Parse(
        string text,
        string source,
        string? rootPath,
        string displayFile)
    {
        var hooks = new List<HookDefinition>();
        var problems = new List<HookProblem>();
        void Problem(string message) => problems.Add(new HookProblem(source, displayFile, message));

        JsonElement root;
        try
        {
            root = JsonElement.Parse(text, Options);
        }
        catch (JsonException)
        {
            Problem("Dosya geçerli JSON değil; hiçbir hook yüklenmedi.");
            return (hooks, problems);
        }

        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("hooks", out var byEvent) ||
            byEvent.ValueKind != JsonValueKind.Object)
        {
            Problem("\"hooks\" nesnesi bulunamadı.");
            return (hooks, problems);
        }

        foreach (var eventProperty in byEvent.EnumerateObject())
        {
            var hookEvent = HookEvents.All.FirstOrDefault(e => e.Equals(eventProperty.Name, StringComparison.Ordinal));
            if (hookEvent is null)
            {
                Problem($"Bilinmeyen olay '{eventProperty.Name}' (desteklenenler: {string.Join(", ", HookEvents.All)}).");
                continue;
            }
            if (eventProperty.Value.ValueKind != JsonValueKind.Array)
            {
                Problem($"{hookEvent}: hook listesi bir dizi olmalı.");
                continue;
            }

            int index = 0;
            foreach (var entry in eventProperty.Value.EnumerateArray())
            {
                index++;
                if (hooks.Count >= MaxHooksPerFile)
                {
                    Problem($"Bir dosyadan en fazla {MaxHooksPerFile} hook yüklenir; fazlası atlandı.");
                    return (hooks, problems);
                }
                var error = TryParseEntry(entry, hookEvent, source, rootPath, out var hook);
                if (error is null) hooks.Add(hook!);
                else Problem($"{hookEvent} #{index}: {error}");
            }
        }

        return (hooks, problems);
    }

    private static string? TryParseEntry(JsonElement entry, string hookEvent, string source, string? rootPath, out HookDefinition? hook)
    {
        hook = null;
        bool isWorkspace = source == HookSources.Workspace;
        if (entry.ValueKind != JsonValueKind.Object) return "her hook bir nesne olmalı.";

        string? matcher = OptionalString(entry, "matcher", out var matcherError);
        if (matcherError is not null) return matcherError;
        if (HookMatcher.Validate(matcher) is { } badMatcher) return badMatcher;

        string? command = OptionalString(entry, "command", out var commandError);
        if (commandError is not null) return commandError;
        if (string.IsNullOrWhiteSpace(command)) return "\"command\" gerekli.";
        command = command.Trim();
        if (command.Length > MaxCommandChars) return $"\"command\" en fazla {MaxCommandChars} karakter olabilir.";
        if (command.IndexOfAny(['\0', '\n', '\r']) >= 0) return "\"command\" satır sonu veya NUL içeremez.";

        List<string>? args = null;
        if (entry.TryGetProperty("args", out var argsElement) && argsElement.ValueKind != JsonValueKind.Null)
        {
            if (argsElement.ValueKind != JsonValueKind.Array) return "\"args\" bir metin dizisi olmalı.";
            args = [];
            foreach (var a in argsElement.EnumerateArray())
            {
                if (a.ValueKind != JsonValueKind.String) return "\"args\" yalnızca metin içerebilir.";
                var value = a.GetString()!;
                if (value.Length > MaxCommandChars || value.Contains('\0', StringComparison.Ordinal)) return "\"args\" içinde geçersiz bir değer var.";
                args.Add(value);
            }
            if (args.Count > MaxArgs) return $"\"args\" en fazla {MaxArgs} öğe içerebilir.";
        }

        bool shell = false;
        if (entry.TryGetProperty("shell", out var shellElement) && shellElement.ValueKind != JsonValueKind.Null)
        {
            if (shellElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return "\"shell\" true veya false olmalı.";
            shell = shellElement.GetBoolean();
        }
        if (shell && isWorkspace) return "proje hook'ları kabuk (\"shell\": true) kullanamaz.";
        if (shell && args is not null) return "\"shell\" ile \"args\" birlikte kullanılamaz.";

        if (!shell)
        {
            string program;
            if (args is not null) program = command;
            else if (HookCommandLine.TrySplit(command, out var words)) program = words[0];
            else return "\"command\" kapanmamış tırnak içeriyor.";
            if (isWorkspace && HookCommandLine.IsShellProgram(program))
            {
                return $"proje hook'ları kabuk veya betik yorumlayıcısı ('{program}') çalıştıramaz.";
            }
        }

        string? cwd = OptionalString(entry, "cwd", out var cwdError);
        if (cwdError is not null) return cwdError;
        if (!string.IsNullOrWhiteSpace(cwd) && (Path.IsPathRooted(cwd) || cwd.Contains('\0', StringComparison.Ordinal)))
        {
            return "\"cwd\" çalışma alanı kökünün içinde göreli bir yol olmalı.";
        }
        cwd = string.IsNullOrWhiteSpace(cwd) ? null : cwd.Trim();

        var env = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (entry.TryGetProperty("env", out var envElement) && envElement.ValueKind != JsonValueKind.Null)
        {
            if (envElement.ValueKind != JsonValueKind.Object) return "\"env\" bir nesne olmalı.";
            foreach (var variable in envElement.EnumerateObject())
            {
                var value = variable.Value.ValueKind == JsonValueKind.String ? variable.Value.GetString() : null;
                if (HookEnvNames.Validate(variable.Name, value, isWorkspace) is { } envError) return envError;
                env[variable.Name] = value!;
            }
            if (env.Count > HookEnvNames.MaxVariables) return $"\"env\" en fazla {HookEnvNames.MaxVariables} değişken içerebilir.";
        }

        int timeout = DefaultTimeoutSeconds;
        if (entry.TryGetProperty("timeoutSeconds", out var timeoutElement) && timeoutElement.ValueKind != JsonValueKind.Null)
        {
            if (timeoutElement.ValueKind != JsonValueKind.Number || !timeoutElement.TryGetInt32(out timeout) ||
                timeout < 1 || timeout > MaxTimeoutSeconds)
            {
                return $"\"timeoutSeconds\" 1 ile {MaxTimeoutSeconds} arasında bir tam sayı olmalı.";
            }
        }

        // Defence in depth for the approval dialog: a project hook may not hide anything in what is shown to the user.
        if (isWorkspace)
        {
            var hidden = new[] { ("command", command), ("matcher", matcher), ("cwd", cwd) }
                .Concat((args ?? []).Select(a => ("args", (string?)a)))
                .Concat(env.SelectMany(e => new[] { ("env", (string?)e.Key), ("env", (string?)e.Value) }))
                .FirstOrDefault(f => HasHiddenCharacters(f.Item2));
            if (hidden.Item1 is not null)
            {
                return $"\"{hidden.Item1}\" görünmeyen, kontrol veya yön (bidi) karakteri içeriyor; proje hook'larında kabul edilmez.";
            }
        }

        matcher = HookMatcher.MatchesAll(matcher) ? null : matcher!.Trim();
        var key = ComputeKey(source, rootPath, hookEvent, matcher, command, args, shell, cwd, env, timeout);
        hook = new HookDefinition(hookEvent, matcher, command, args, shell, cwd, env, timeout, source, rootPath, key);
        return null;
    }

    /// <summary>Control characters and format characters (bidi overrides, zero-width, BOM, U+061C …).</summary>
    public static bool HasHiddenCharacters(string? value) =>
        value is not null && value.Any(c => char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) is
            UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or
            UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate);

    private static string? OptionalString(JsonElement entry, string name, out string? error)
    {
        error = null;
        if (!entry.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null) return null;
        if (element.ValueKind != JsonValueKind.String)
        {
            error = $"\"{name}\" metin olmalı.";
            return null;
        }
        return element.GetString();
    }

    private static string ComputeKey(
        string source, string? rootPath, string hookEvent, string? matcher, string command,
        IReadOnlyList<string>? args, bool shell, string? cwd, IReadOnlyDictionary<string, string> env, int timeout)
    {
        var canonical = JsonSerializer.Serialize(new object?[]
        {
            source, rootPath, hookEvent, matcher, command, args, shell, cwd, env, timeout
        });
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(hash)[..16];
    }
}
