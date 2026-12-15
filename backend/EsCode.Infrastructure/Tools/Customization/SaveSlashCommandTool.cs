using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Commands;
using EsCode.Application.Services.Customization;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools.Customization;

/// <summary><c>save_slash_command</c>: writes <c>.escode/commands/&lt;name&gt;.md</c> in the format the IDE loads.</summary>
public sealed class SaveSlashCommandTool : IToolHandler
{
    private readonly CustomizationFileWriter _writer;

    public SaveSlashCommandTool(CustomizationFileWriter writer)
    {
        _writer = writer;
    }

    public string Name => "save_slash_command";

    public string Description =>
        "Create (or, with replace=true, update) a project SLASH COMMAND. Use ONLY when the user asks for a command. A slash " +
        "command is a saved prompt: when the user types /<name> <text>, the prompt is sent instead, with $ARGUMENTS replaced " +
        "by <text>. (For reusable instructions/know-how use save_skill instead.) This tool writes .escode/commands/<name>.md " +
        "(front matter with description and optional mode, then the prompt); never create that file with write_file.";

    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.WriteFiles;

    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            name = new { type = "string", description = $"Command name without '/': {CustomizationPaths.NameRuleText}." },
            description = new { type = "string", description = "One sentence shown in the slash menu." },
            prompt = new { type = "string", description = "The prompt text sent to the agent. Put $ARGUMENTS where the user's text after the command goes." },
            mode = new { type = "string", description = "Optional mode id the command runs in (e.g. \"ask\", \"plan\", \"agent\"). It can never grant more than the user's chosen mode." },
            replace = new { type = "boolean", description = "true only to overwrite an existing command the user asked to change. Default false." },
            root = new { type = "string", description = "Workspace root name (only when several roots are open; default: the first root)." }
        },
        required = new[] { "name", "description", "prompt" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var args = CustomizationToolArgs.Parse(argumentsJson);
        var name = CustomizationPaths.NormalizeName(args.Text("name", "command"));
        var description = SkillFileFormat.OneLine(args.Text("description", "summary"));
        var prompt = args.Text("prompt", "template", "content", "body")?.Replace("\r\n", "\n").Trim() ?? string.Empty;
        var mode = args.Text("mode", "modeId")?.Trim();

        if (!CustomizationPaths.IsValidName(name)) return Fail($"Parameter error: 'name' must be {CustomizationPaths.NameRuleText}.");
        if (SlashCommandText.ReservedNames.Contains(name)) return Fail($"'/{name}' is a built-in command of the IDE; choose another name.");
        if (description.Length == 0) return Fail("Parameter error: 'description' is required (one sentence).");
        if (prompt.Length == 0) return Fail("Parameter error: 'prompt' is required.");

        var sb = new StringBuilder();
        sb.Append("---\n").Append("description: ").Append(description).Append('\n');
        if (!string.IsNullOrWhiteSpace(mode)) sb.Append("mode: ").Append(mode).Append('\n');
        sb.Append("---\n\n").Append(prompt).Append('\n');
        var content = sb.ToString();

        if (Encoding.UTF8.GetByteCount(content) > SlashCommandService.MaxFileBytes)
        {
            return Fail($"The command is larger than {SlashCommandService.MaxFileBytes / 1024} KB; shorten the prompt.");
        }
        if (!SlashCommandFileParser.TryParse(name, content, SlashCommand.WorkspaceSource, out _, out var parseError))
        {
            return Fail($"The command would not load: {parseError}");
        }

        return await _writer.SaveAsync(
            context,
            args.Text("root"),
            CustomizationPaths.CommandFile(name),
            content,
            args.Flag("replace"),
            $"The user runs it by typing /{name} in chat; it is listed in the Rules & Skills panel.",
            ct);
    }

    private static ToolExecutionResult Fail(string message) => new(true, false, message);
}
