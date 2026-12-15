using EsCode.Application.Models;

namespace EsCode.Application.Services.Commands;

/// <summary>The built-in commands that run as a prompt (the app-only ones such as <c>/clear</c> live in the desktop app).</summary>
public static class BuiltInSlashCommands
{
    public static readonly SlashCommand Review = new(
        "review",
        "Çalışma ağacındaki değişiklikleri incele",
        SlashCommand.BuiltInSource,
        null,
        null,
        """
        Review the uncommitted changes in the working tree.
        1. Use `git_status` to list the changed files, then `git_diff` (and `read_file` where the diff lacks context) to read them.
        2. Look for bugs, missing error handling, security problems, missing or weak tests and inconsistencies with the surrounding code.
        3. Do not modify any file. Report your findings grouped by severity (critical, important, minor), each with the file and line and a concrete suggestion. Say so plainly if the changes look good.

        Extra focus from the user (may be empty): $ARGUMENTS
        """);

    public static readonly SlashCommand Init = new(
        "init",
        "Projeyi incele ve AGENTS.md taslağı oluştur",
        SlashCommand.BuiltInSource,
        null,
        null,
        """
        Inspect this project and draft an `AGENTS.md` file for AI coding agents working in it.
        1. Look at the directory layout, the manifests (package.json, *.csproj, pyproject.toml, ...), the README and existing rule files.
        2. The draft must cover: a short project overview, how to install, build, run and test (exact commands), the code layout, coding conventions you can observe, and anything an agent must not do.
        3. Keep it concise (under about 150 lines) and only state what you verified in the files.
        4. If `AGENTS.md` already exists, propose an improved version instead of discarding its content. If you can write files in this mode, write it to `AGENTS.md` in the workspace root (the change goes through the normal diff review); otherwise give the complete draft in your answer.

        Extra notes from the user (may be empty): $ARGUMENTS
        """);

    public static IReadOnlyList<SlashCommand> All { get; } = [Init, Review];
}
