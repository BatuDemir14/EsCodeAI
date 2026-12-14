using System.Text;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Application.Services.Rules;

namespace EsCode.Application.Services.Commands;

/// <summary>
/// Loads custom commands from <c>&lt;data dir&gt;/commands/*.md</c> (user) and <c>.escode/commands/*.md</c> in each
/// workspace root. The files are untrusted project content: they are read only from inside their real
/// directory (a symbolic link that leaves it is skipped), size- and count-capped, and their text is only ever
/// used as the user's prompt. Precedence: built-in names cannot be taken at all; on a user/workspace collision the
/// user's command keeps the name and the workspace one is listed as shadowed (invocable only as
/// <c>/workspace:name</c>); the first root wins among roots. Files are read on every call, so edits show up at once.
/// </summary>
public sealed class SlashCommandService : ISlashCommandService
{
    /// <summary>Bytes a command file may have; a larger file is skipped, never cut.</summary>
    public const int MaxFileBytes = 16 * 1024;

    /// <summary>Files read from one commands directory.</summary>
    public const int MaxFilesPerDirectory = 50;

    public const string WorkspaceDirectory = ".escode/commands";
    public const string UserDirectoryName = "commands";

    private readonly IAppDataPaths _paths;

    public SlashCommandService(IAppDataPaths paths)
    {
        _paths = paths;
    }

    public SlashCommandCatalog Load(IReadOnlyList<string> workspaceRoots)
    {
        var problems = new List<SlashCommandProblem>();
        var byName = new Dictionary<string, SlashCommand>(StringComparer.OrdinalIgnoreCase);

        foreach (var command in ReadDirectory(Path.Combine(_paths.DataRoot, UserDirectoryName), null, SlashCommand.UserSource, UserDirectoryName, problems))
        {
            byName[command.Name] = command;
        }

        var workspaceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shadowed = new List<SlashCommand>();
        foreach (var root in workspaceRoots.Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            var realRoot = WorkspacePathGuard.ResolveRealPath(root);
            if (realRoot is null || !Directory.Exists(realRoot)) continue;
            var directory = Path.Combine(realRoot, ".escode", "commands");
            foreach (var command in ReadDirectory(directory, realRoot, SlashCommand.WorkspaceSource, WorkspaceDirectory, problems))
            {
                if (!workspaceNames.Add(command.Name)) continue; // the first root wins among roots
                if (byName.ContainsKey(command.Name))
                {
                    // The user's own command keeps the name; the project's stays listed, reachable as /workspace:name.
                    shadowed.Add(command with { Shadowed = true });
                }
                else
                {
                    byName[command.Name] = command;
                }
            }
        }

        var commands = BuiltInSlashCommands.All
            .Concat(byName.Values)
            .Concat(shadowed)
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Shadowed)
            .ToList();
        return new SlashCommandCatalog(commands, problems);
    }

    public SlashCommandInvocation? TryExpand(string? prompt, IReadOnlyList<string> workspaceRoots)
    {
        if (!SlashCommandText.TryParseInvocation(prompt, out var name, out var arguments)) return null;
        var command = Load(workspaceRoots).Find(name);
        return command is null
            ? null
            : new SlashCommandInvocation(command, arguments, SlashCommandText.Expand(command.Template, arguments));
    }

    /// <param name="containingRoot">Real path the directory must lie in (the workspace root); null for the user directory.</param>
    private static List<SlashCommand> ReadDirectory(
        string directory,
        string? containingRoot,
        string source,
        string displayDirectory,
        List<SlashCommandProblem> problems)
    {
        var found = new List<SlashCommand>();
        if (!Directory.Exists(directory)) return found;

        var realDirectory = WorkspacePathGuard.ResolveRealPath(directory);
        if (realDirectory is null || (containingRoot is not null && !WorkspacePathGuard.IsInside(containingRoot, realDirectory)))
        {
            problems.Add(new SlashCommandProblem(source, displayDirectory, "Klasör çalışma alanının dışına işaret ediyor; atlandı."));
            return found;
        }

        List<string> files;
        try
        {
            files = Directory.EnumerateFiles(realDirectory, "*.md")
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => f, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return found;
        }

        if (files.Count > MaxFilesPerDirectory)
        {
            problems.Add(new SlashCommandProblem(source, displayDirectory, $"En fazla {MaxFilesPerDirectory} komut dosyası okunur; {files.Count - MaxFilesPerDirectory} dosya atlandı."));
            files = files.Take(MaxFilesPerDirectory).ToList();
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            var display = $"{displayDirectory}/{fileName}";
            var name = SlashCommandText.NameFromFileName(fileName);
            if (name is null)
            {
                problems.Add(new SlashCommandProblem(source, display, "Geçersiz komut adı: küçük harf, rakam, '-' ve '_' kullanın (en fazla 40 karakter)."));
                continue;
            }
            if (SlashCommandText.ReservedNames.Contains(name))
            {
                problems.Add(new SlashCommandProblem(source, display, $"'/{name}' yerleşik bir komut; bu dosya kullanılmadı."));
                continue;
            }
            if (!seen.Add(name)) continue;

            if (!TryRead(realDirectory, file, out var text, out var readError))
            {
                problems.Add(new SlashCommandProblem(source, display, readError));
                continue;
            }
            if (SlashCommandFileParser.TryParse(name, text, source, out var command, out var parseError))
            {
                found.Add(command!);
            }
            else
            {
                problems.Add(new SlashCommandProblem(source, display, parseError!));
            }
        }

        return found;
    }

    private static bool TryRead(string realDirectory, string file, out string text, out string error)
    {
        text = string.Empty;
        error = string.Empty;
        var realPath = WorkspacePathGuard.ResolveRealPath(file);
        if (realPath is null || !WorkspacePathGuard.IsInside(realDirectory, realPath) || !File.Exists(realPath))
        {
            error = "Dosya komut klasörünün dışına işaret ediyor; atlandı.";
            return false;
        }

        try
        {
            using var stream = new FileStream(realPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[MaxFileBytes + 1];
            int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (read > MaxFileBytes)
            {
                error = $"Dosya {MaxFileBytes / 1024} KB sınırını aşıyor; atlandı.";
                return false;
            }
            if (Array.IndexOf(buffer, (byte)0, 0, read) >= 0)
            {
                error = "Dosya metin değil; atlandı.";
                return false;
            }
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetString(buffer, 0, read);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = "Dosya okunamadı.";
            return false;
        }
    }
}
