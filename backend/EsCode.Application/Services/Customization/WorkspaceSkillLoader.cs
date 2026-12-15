using System.Text;
using EsCode.Application.Services.Rules;
using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Customization;

/// <summary>
/// Reads the skills of a workspace: every <c>SKILL.md</c> below <c>.escode/skills</c> and <c>.ai/skills</c>; the
/// folder that holds it is the slash name. Project content: only files whose real path stays inside the real root
/// are read, each is size-capped, and at most <see cref="MaxSkills"/> are loaded.
/// </summary>
public static class WorkspaceSkillLoader
{
    public const int MaxFileBytes = 64 * 1024;
    public const int MaxSkills = 50;

    /// <summary>The workspace skills of <paramref name="workspaceRoot"/> whose names <paramref name="taken"/> does not hold.</summary>
    public static async Task<List<AgentSkill>> LoadAsync(string? workspaceRoot, ISet<string> taken, CancellationToken ct = default)
    {
        var found = new List<AgentSkill>();
        if (string.IsNullOrWhiteSpace(workspaceRoot)) return found;
        var realRoot = WorkspacePathGuard.ResolveRealPath(workspaceRoot);
        if (realRoot is null || !Directory.Exists(realRoot)) return found;

        foreach (var relativeDir in new[] { CustomizationPaths.SkillsDirectory, CustomizationPaths.LegacySkillsDirectory })
        {
            var dir = Path.Combine(realRoot, relativeDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(dir)) continue;
            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir, CustomizationPaths.SkillFileName, SearchOption.AllDirectories)
                    .OrderBy(f => f, StringComparer.Ordinal)
                    .Take(MaxSkills)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                if (found.Count >= MaxSkills) return found;
                var folderName = Path.GetFileName(Path.GetDirectoryName(file)) ?? string.Empty;
                var text = await TryReadAsync(realRoot, file, ct);
                if (text is null) continue;

                // The front matter's `command` is the slash command; without a valid one, the folder name is.
                var (name, description, command, body) = SkillFileFormat.ParseAll(text);
                var fromFrontMatter = CustomizationPaths.NormalizeName(command);
                var slash = CustomizationPaths.IsValidName(fromFrontMatter) ? fromFrontMatter : CustomizationPaths.NormalizeName(folderName);
                if (slash.Length == 0 || !taken.Add(slash)) continue;

                found.Add(new AgentSkill
                {
                    Id = $"ws-skill-{slash}",
                    SlashCommand = slash,
                    Name = name ?? slash,
                    Description = description ?? string.Empty,
                    InstructionsMarkdown = body,
                    IsEnabled = true,
                    Source = "workspace",
                    FilePath = Path.GetRelativePath(realRoot, file).Replace('\\', '/')
                });
            }
        }
        return found;
    }

    private static async Task<string?> TryReadAsync(string realRoot, string file, CancellationToken ct)
    {
        var realPath = WorkspacePathGuard.ResolveRealPath(file);
        if (realPath is null || !WorkspacePathGuard.IsInside(realRoot, realPath)) return null;
        try
        {
            await using var stream = new FileStream(realPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[MaxFileBytes + 1];
            int read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
            if (read > MaxFileBytes || Array.IndexOf(buffer, (byte)0, 0, read) >= 0) return null;
            return new UTF8Encoding(false).GetString(buffer, 0, read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
