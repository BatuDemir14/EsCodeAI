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
        "A skill is reusable step-by-step instructions; it is activated when the user types /<name> in chat and then appears " +
        "in the 'Rules & Skills' panel. This tool writes .escode/skills/<name>/SKILL.md itself (front matter with name and " +
        "description, then the Markdown instructions); never create that file with write_file. The change goes through the " +
        "normal file approval/review.";

    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.WriteFiles;

    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            name = new { type = "string", description = $"Slash name of the skill, without '/': {CustomizationPaths.NameRuleText}." },
            description = new { type = "string", description = "One sentence: what the skill does and when to use it." },
            instructions = new { type = "string", description = "The skill body in Markdown: a title and numbered steps the agent must follow. Do not include front matter." },
            replace = new { type = "boolean", description = "true only to overwrite an existing skill the user asked to change. Default false." },
            root = new { type = "string", description = "Workspace root name (only when several roots are open; default: the first root)." }
        },
        required = new[] { "name", "description", "instructions" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var args = CustomizationToolArgs.Parse(argumentsJson);
        var name = CustomizationPaths.NormalizeName(args.Text("name", "slash", "slashCommand", "slash_command"));
        var description = SkillFileFormat.OneLine(args.Text("description", "summary"));
        var instructions = args.Text("instructions", "content", "body", "markdown")?.Trim() ?? string.Empty;

        if (!CustomizationPaths.IsValidName(name))
        {
            return Fail($"Parameter error: 'name' must be {CustomizationPaths.NameRuleText}.");
        }
        if (SlashCommandText.ReservedNames.Contains(name))
        {
            return Fail($"'/{name}' is a built-in command of the IDE; choose another name.");
        }
        if (description.Length == 0) return Fail("Parameter error: 'description' is required (one sentence).");
        if (instructions.Length == 0) return Fail("Parameter error: 'instructions' is required (Markdown steps).");
        if (instructions.StartsWith("---", StringComparison.Ordinal))
        {
            instructions = SkillFileFormat.Parse(instructions).Body;
        }

        var content = SkillFileFormat.Compose(name, description, instructions);
        if (Encoding.UTF8.GetByteCount(content) > WorkspaceSkillLoader.MaxFileBytes)
        {
            return Fail($"The skill is larger than {WorkspaceSkillLoader.MaxFileBytes / 1024} KB; shorten the instructions.");
        }

        var stored = await _stored.GetSkillsAsync(null, ct);
        if (stored.Any(s => string.Equals(CustomizationPaths.NormalizeName(s.SlashCommand), name, StringComparison.Ordinal)))
        {
            return Fail($"The user already has a skill /{name} stored in the IDE; it would hide this file. Choose another name.");
        }

        return await _writer.SaveAsync(
            context,
            args.Text("root"),
            CustomizationPaths.SkillFile(name),
            content,
            args.Flag("replace"),
            $"The skill is used when the user types /{name}; it is listed in the Rules & Skills panel.",
            ct);
    }

    private static ToolExecutionResult Fail(string message) => new(true, false, message);
}
