using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Customization;
using EsCode.Application.Services.Hooks;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools.Customization;

/// <summary>
/// <c>save_hook</c>: adds (or replaces) one entry in the project's <c>.escode/hooks.json</c>. Hooks run commands, so
/// two human decisions stand between this tool and a running hook: the file change itself is always asked about
/// (protected path, every permission mode), and the changed file loses its hook approval, so its hooks stay off until
/// the user reviews and approves them in the hooks panel. The user's own <c>hooks.json</c> is never written here.
/// </summary>
public sealed class SaveHookTool : IToolHandler
{
    private readonly CustomizationFileWriter _writer;

    public SaveHookTool(CustomizationFileWriter writer)
    {
        _writer = writer;
    }

    public string Name => "save_hook";

    public string Description =>
        "Add (or, with replace_key, change) a project HOOK in .escode/hooks.json. Use ONLY when the user explicitly asks for a " +
        "hook. A hook is a command the IDE runs automatically: PreToolUse (before a tool call; exit code 2 blocks it), " +
        "PostToolUse (after a tool call, e.g. run a formatter on $ESCODE_FILE_PATH), UserPromptSubmit (when the user sends a " +
        "message) or Stop (when the agent finishes). The user must approve the file change, and the hook does not run until the " +
        "user also approves it in the hooks panel. Project hooks run one program directly (no shell, no bash/powershell/python " +
        "-c); never edit .escode/hooks.json with write_file or edit_file.";

    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.WriteFiles;

    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            @event = new { type = "string", @enum = HookEvents.All.ToArray(), description = "When the hook runs." },
            command = new { type = "string", description = "The command line, e.g. \"npx prettier --write $ESCODE_FILE_PATH\". Placeholders: $ESCODE_FILE_PATH, $ESCODE_TOOL_NAME, $ESCODE_WORKSPACE." },
            matcher = new { type = "string", description = "PreToolUse/PostToolUse only: tool names it applies to, '|' separated (e.g. \"write_file|edit_file\"). Empty = all tools." },
            timeout_seconds = new { type = "integer", description = $"Optional, 1-{HookConfigParser.MaxTimeoutSeconds}; default {HookConfigParser.DefaultTimeoutSeconds}." },
            cwd = new { type = "string", description = "Optional working directory relative to the workspace root." },
            replace_key = new { type = "string", description = "Key of an existing hook to replace (from list_ide_customizations). Omit to add a new hook." },
            root = new { type = "string", description = "Workspace root name (only when several roots are open; default: the first root)." }
        },
        required = new[] { "event", "command" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var args = CustomizationToolArgs.Parse(argumentsJson);
        var hookEvent = args.Text("event", "hook_event", "hookEvent", "type") ?? string.Empty;
        var command = args.Text("command", "cmd") ?? string.Empty;
        var timeout = args.Number("timeout_seconds", out var badTimeout);
        if (timeout is null && !badTimeout) timeout = args.Number("timeoutSeconds", out badTimeout);
        if (badTimeout) return Fail($"Parameter error: 'timeout_seconds' must be a whole number from 1 to {HookConfigParser.MaxTimeoutSeconds}.");
        if (string.IsNullOrWhiteSpace(command)) return Fail("Parameter error: 'command' is required.");

        var (location, error) = _writer.Resolve(context, args.Text("root"), CustomizationPaths.HooksFile);
        if (location is null) return Fail(error!);
        var realRoot = WorkspacePathGuard.ResolveRealPath(location.Root.Path) ?? location.Root.Path;

        var existing = await _writer.ReadExistingAsync(location, ct);
        var input = new HookEntryInput(
            hookEvent,
            args.Text("matcher", "tools", "tool"),
            command,
            Args: null,
            Shell: false,
            Cwd: args.Text("cwd"),
            TimeoutSeconds: timeout);
        var edit = HookFileEditor.Upsert(
            existing, input, args.Text("replace_key", "replaceKey", "key"), HookSources.Workspace, realRoot, CustomizationPaths.HooksFile);
        if (!edit.Ok) return Fail($"The hook was not saved: {edit.Error}");

        return await _writer.WriteAsync(
            context,
            location,
            existing,
            edit.Text!,
            $"Hook key: {edit.Hook!.Key}. IMPORTANT: the hook does NOT run yet. Tell the user to open the Rules & Skills panel " +
            "(Hooks section) and approve the project hook file; until then it stays off.",
            ct);
    }

    private static ToolExecutionResult Fail(string message) => new(true, false, message);
}
