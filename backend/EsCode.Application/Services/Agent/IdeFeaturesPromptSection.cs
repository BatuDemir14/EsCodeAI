using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Application.Services.Agent;

/// <summary>
/// A short map of the IDE's own customisation features and the tools that manage them, added for modes that may
/// write files (the save tools need <see cref="ToolPermissionFlags.WriteFiles"/>). Fixed text: it stays in the cached prefix.
/// </summary>
public static class IdeFeaturesPromptSection
{
    public const string Text = """

        ## EsCode IDE features
        Only when the user asks for one of these, use the matching tool (call list_ide_customizations first); never write these files with write_file/edit_file:
        - Skill (save_skill): reusable instructions in .escode/skills/<command>/SKILL.md, activated when the user types /<command>; 'name' is only the display name.
        - Slash command (save_slash_command): a saved prompt in .escode/commands/<name>.md; $ARGUMENTS is replaced by the text after /<name>.
        - Rule (save_project_rule): an always-on convention in .escode/rules/<name>.md.
        - Hook (save_hook): a command in .escode/hooks.json run on PreToolUse, PostToolUse, UserPromptSubmit or Stop. It runs only after the user approves it; say so.
        Names: lower-case letters, digits, '-' and '_'. The user sees the result in the Rules & Skills panel.
        """;

    public static string For(ModeProfile mode) =>
        mode.Permissions.HasFlag(ToolPermissionFlags.WriteFiles) ? Text : string.Empty;
}
