using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Commands;
using EsCode.Application.Services.Customization;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools.Customization;

/// <summary><c>save_skill</c>: writes <c>.escode/skills/&lt;name&gt;/SKILL.md</c> in the format the IDE loads.</summary>
public sealed class SaveSkillTool : IToolHandler
{
    private readonly CustomizationFileWriter _writer;
    private readonly IRulesSkillsService _stored;

    public SaveSkillTool(CustomizationFileWriter writer, IRulesSkillsService stored)
    {
        _writer = writer;
        _stored = stored;
    }

    public string Name => "save_skill";

    public string Description =>
        "Create (or, with replace=true, update) a project SKILL that EsCode loads. Use ONLY when the user asks for a skill. " +
        "A skill is reusable step-by-step instructions; it is activated when the user types /<command> in chat and then appears " +
        "in the 'Rules & Skills' panel. 'command' is what the user types after '/'; 'name' is only the display name. If the " +
        "user says e.g. 'call it X, invoke it with /y', pass name=\"X\" and command=\"y\". This tool writes " +
        ".escode/skills/<command>/SKILL.md itself (front matter, then the Markdown instructions); never create that file with " +
        "write_file. The change goes through the normal file approval/review.";

    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.WriteFiles;

    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            command = new { type = "string", description = $"The slash command = what the user types after '/', without the '/': {CustomizationPaths.NameRuleText}." },
            name = new { type = "string", description = "Optional display name shown in the panel (free text, e.g. \"React Native Test\"). Defaults to the command." },
            description = new { type = "string", description = "One sentence: what the skill does and when to use it." },
            instructions = new { type = "string", description = "The skill body in Markdown: a title and numbered steps the agent must follow. Do not include front matter." },
            replace = new { type = "boolean", description = "true only to overwrite an existing skill the user asked to change. Default false." },
            root = new { type = "string", description = "Workspace root name (only when several roots are open; default: the first root)." }
        },
        required = new[] { "command", "description", "instructions" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var args = CustomizationToolArgs.Parse(argumentsJson);
        var rawCommand = args.Text("command", "slash", "slashCommand", "slash_command");
        var displayName = SkillFileFormat.OneLine(args.Text("name", "displayName", "display_name", "title"));
        var description = SkillFileFormat.OneLine(args.Text("description", "summary"));
        var instructions = args.Text("instructions", "content", "body", "markdown")?.Trim() ?? string.Empty;

        string command;
        if (!string.IsNullOrWhiteSpace(rawCommand))
        {
            command = CustomizationPaths.NormalizeName(rawCommand);
            if (!CustomizationPaths.IsValidName(command))
            {
                return Fail($"Parameter error: 'command' (what the user types after '/') must be {CustomizationPaths.NameRuleText}.");
            }
        }
        else
        {
            // Only a name: one that is already a valid command is the command (and the name); otherwise the command is
            // derived from it and the name stays as written.
            var asIs = CustomizationPaths.NormalizeName(displayName);
            if (CustomizationPaths.IsValidName(asIs))
            {
                command = asIs;
                displayName = asIs;
            }
            else
            {
                command = CustomizationPaths.CommandFromDisplayName(displayName);
            }
            if (command.Length == 0)
            {
                return Fail($"Parameter error: 'command' is required (what the user types after '/'): {CustomizationPaths.NameRuleText}.");
            }
        }
        if (displayName.Length == 0) displayName = command;

        if (SlashCommandText.ReservedNames.Contains(command))
        {
            return Fail($"'/{command}' is a built-in command of the IDE; choose another command.");
        }
        if (description.Length == 0) return Fail("Parameter error: 'description' is required (one sentence).");
        if (instructions.Length == 0) return Fail("Parameter error: 'instructions' is required (Markdown steps).");
        if (instructions.StartsWith("---", StringComparison.Ordinal))
        {
            instructions = SkillFileFormat.Parse(instructions).Body;
        }

        var content = SkillFileFormat.Compose(displayName, command, description, instructions);
        if (Encoding.UTF8.GetByteCount(content) > WorkspaceSkillLoader.MaxFileBytes)
        {
            return Fail($"The skill is larger than {WorkspaceSkillLoader.MaxFileBytes / 1024} KB; shorten the instructions.");
        }

        var path = CustomizationPaths.SkillFile(command);
        var known = await _stored.GetSkillsAsync(context.WorkspacePath, ct);
        var clash = known.FirstOrDefault(s =>
            string.Equals(CustomizationPaths.NormalizeName(s.SlashCommand), command, StringComparison.Ordinal) &&
            !string.Equals(s.FilePath, path, StringComparison.Ordinal));
        if (clash is not null)
        {
            var where = clash.FilePath ?? "stored in the IDE by the user";
            return Fail($"Another skill already uses /{command} ({where}). Choose another command.");
        }

        return await _writer.SaveAsync(
            context,
            args.Text("root"),
            path,
            content,
            args.Flag("replace"),
            $"The skill '{displayName}' is used when the user types /{command}; it is listed in the Rules & Skills panel.",
            ct);
    }

    private static ToolExecutionResult Fail(string message) => new(true, false, message);
}
