using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Customization;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Tools.Customization;

/// <summary>
/// <c>list_ide_customizations</c>: what the IDE has loaded for the open workspace (skills, slash commands, rules,
/// hooks), with the file each comes from, so the model can update the right file or pick a free name.
/// </summary>
public sealed class ListCustomizationsTool : IToolHandler
{
    private const int MaxDescriptionChars = 140;

    private readonly IRulesSkillsService _rulesSkills;
    private readonly ISlashCommandService _commands;
    private readonly IProjectRulesLoader _projectRules;
    private readonly IHookCatalogService _hooks;

    public ListCustomizationsTool(
        IRulesSkillsService rulesSkills,
        ISlashCommandService commands,
        IProjectRulesLoader projectRules,
        IHookCatalogService hooks)
    {
        _rulesSkills = rulesSkills;
        _commands = commands;
        _projectRules = projectRules;
        _hooks = hooks;
    }

    public string Name => "list_ide_customizations";

    public string Description =>
        "List the EsCode IDE customizations of the open workspace: skills, slash commands, rules and hooks, with the file each " +
        "one lives in and hook keys. Call it before save_skill / save_slash_command / save_project_rule / save_hook to avoid " +
        "duplicate names and to find the file to change.";

    public ToolPermissionFlags RequiredPermissions => ToolPermissionFlags.ReadFiles;

    public object ParametersSchema => new { type = "object", properties = new { } };

    public async Task<ToolExecutionResult> ExecuteAsync(string argumentsJson, ToolExecutionContext context, CancellationToken ct = default)
    {
        var roots = context.Workspace.Roots.Select(r => r.Path).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        var sb = new StringBuilder();

        var skills = new List<AgentSkill>();
        foreach (var root in roots.Count == 0 ? [null] : roots.Cast<string?>())
        {
            foreach (var skill in await _rulesSkills.GetSkillsAsync(root, ct))
            {
                if (skills.All(s => s.Id != skill.Id)) skills.Add(skill);
            }
        }
        sb.AppendLine($"## Skills ({skills.Count}) — {CustomizationPaths.SkillsDirectory}/<command>/{CustomizationPaths.SkillFileName}, activated by /<command>");
        foreach (var s in skills)
        {
            var where = s.FilePath is { } path ? path : "stored in the IDE by the user (not a file; do not change)";
            var off = s.IsEnabled ? string.Empty : " [disabled]";
            var title = string.IsNullOrWhiteSpace(s.Name) || string.Equals(s.Name, s.SlashCommand, StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : $" · name \"{Short(s.Name)}\"";
            sb.AppendLine($"- /{s.SlashCommand}{title}{off}: {Short(s.Description.Length > 0 ? s.Description : s.Name)} ({where})");
        }

        var commands = _commands.Load(roots).Commands.Where(c => c.Source != SlashCommand.BuiltInSource).ToList();
        sb.AppendLine();
        sb.AppendLine($"## Slash commands ({commands.Count}) — {CustomizationPaths.CommandsDirectory}/<name>.md");
        foreach (var c in commands)
        {
            var where = c.Source == SlashCommand.WorkspaceSource ? CustomizationPaths.CommandFile(c.Name) : "user's own commands folder (do not change)";
            sb.AppendLine($"- /{c.InvocationName}: {Short(c.Description)} ({where})");
        }

        var rules = (await _rulesSkills.GetRulesAsync(ct)).ToList();
        var ruleFiles = roots.Count == 0 ? [] : _projectRules.Load(roots).Files;
        sb.AppendLine();
        sb.AppendLine($"## Rules — project rule files ({CustomizationPaths.RulesDirectory}/<name>.md, AGENTS.md, CLAUDE.md, .cursorrules)");
        foreach (var f in ruleFiles) sb.AppendLine($"- {f.RelativePath}{(f.Omitted ? " (left out: rule budget full)" : string.Empty)}");
        foreach (var r in rules) sb.AppendLine($"- [user rule stored in the IDE, do not change] {r.Name}{(r.IsEnabled ? string.Empty : " [disabled]")}");
        if (ruleFiles.Count == 0 && rules.Count == 0) sb.AppendLine("- (none)");

        var catalog = _hooks.Load(roots);
        sb.AppendLine();
        sb.AppendLine($"## Hooks — {CustomizationPaths.HooksFile} (project) and the user's own hooks.json");
        foreach (var file in catalog.Files)
        {
            var label = file.Source == HookSources.Workspace
                ? $"{CustomizationPaths.HooksFile} ({(file.Approved ? "approved" : "NOT approved: these hooks do not run")})"
                : "user's hooks.json (do not change)";
            sb.AppendLine($"- {label}");
            foreach (var h in file.Hooks)
            {
                var matcher = h.Matcher is null ? string.Empty : $" [{h.Matcher}]";
                sb.AppendLine($"  - key {h.Key}: {h.Event}{matcher} → {h.DisplayCommand}{(catalog.IsEnabled(h) ? string.Empty : " [disabled]")}");
            }
        }
        if (catalog.Files.Count == 0) sb.AppendLine("- (none)");

        return new ToolExecutionResult(true, true, sb.ToString().TrimEnd());
    }

    private static string Short(string text)
    {
        var one = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
        return one.Length > MaxDescriptionChars ? one[..MaxDescriptionChars].TrimEnd() + "…" : one;
    }
}
