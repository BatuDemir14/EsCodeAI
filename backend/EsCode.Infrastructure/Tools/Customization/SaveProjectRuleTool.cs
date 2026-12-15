using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Customization;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools.Customization;

/// <summary><c>save_project_rule</c>: writes <c>.escode/rules/&lt;name&gt;.md</c>, which goes into every system prompt.</summary>
public sealed class SaveProjectRuleTool : IToolHandler
{
    private readonly CustomizationFileWriter _writer;

    public SaveProjectRuleTool(CustomizationFileWriter writer)
    {
        _writer = writer;
    }

    public string Name => "save_project_rule";

    public string Description =>
        "Create (or, with replace=true, update) a project RULE. Use ONLY when the user asks for a rule/convention. Rules are " +
        "always-on conventions added to the agent's instructions on every turn (keep them short: all rule files together " +
        $"are capped at about {ProjectRulesLoader.MaxTotalTokens} tokens). This tool writes .escode/rules/<name>.md as plain " +
        "Markdown; never create that file with write_file.";

    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.WriteFiles;

    public object ParametersSchema => new
    {
        type = "object",
        properties = new
        {
            name = new { type = "string", description = $"File name of the rule without extension: {CustomizationPaths.NameRuleText}." },
            content = new { type = "string", description = "The rule in Markdown: a '# Title' line and short bullet points." },
            replace = new { type = "boolean", description = "true only to overwrite an existing rule the user asked to change. Default false." },
            root = new { type = "string", description = "Workspace root name (only when several roots are open; default: the first root)." }
        },
        required = new[] { "name", "content" }
    };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var args = CustomizationToolArgs.Parse(argumentsJson);
        var name = CustomizationPaths.NormalizeName(args.Text("name", "title"));
        var content = args.Text("content", "rule", "body", "markdown")?.Replace("\r\n", "\n").Trim() ?? string.Empty;

        if (!CustomizationPaths.IsValidName(name))
        {
            return new ToolExecutionResult(true, false, $"Parameter error: 'name' must be {CustomizationPaths.NameRuleText}.");
        }
        if (content.Length == 0) return new ToolExecutionResult(true, false, "Parameter error: 'content' is required.");
        content += "\n";
        if (Encoding.UTF8.GetByteCount(content) > ProjectRulesLoader.MaxFileBytes)
        {
            return new ToolExecutionResult(true, false, "The rule is too large; keep rules short.");
        }

        return await _writer.SaveAsync(
            context,
            args.Text("root"),
            CustomizationPaths.RuleFile(name),
            content,
            args.Flag("replace"),
            "The rule applies from the next message on; it is listed in the Rules & Skills panel.",
            ct);
    }
}
