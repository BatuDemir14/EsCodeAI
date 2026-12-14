using System.Buffers;

namespace EsCode.Infrastructure.Mcp;

/// <summary>
/// Turns a configured command into what <see cref="System.Diagnostics.Process"/> starts, without a shell. A relative
/// path (<c>./server</c>) is taken relative to the server's working directory. On Windows a bare name is looked up in
/// PATH with PATHEXT; a <c>.cmd</c>/<c>.bat</c> script (npx, for example) can only run through <c>cmd.exe</c>, so it is
/// started as <c>cmd.exe /d /s /c</c> and arguments with characters cmd.exe interprets are refused.
/// </summary>
internal static class McpCommandResolver
{
    private static readonly SearchValues<char> CmdMetaCharacters = SearchValues.Create("&|<>^%\"\r\n!()");

    public static (string FileName, IReadOnlyList<string> Arguments) Resolve(
        string command,
        IReadOnlyList<string> args,
        string workingDirectory)
    {
        if (string.IsNullOrWhiteSpace(command)) throw new InvalidOperationException("Komut boş.");
        command = command.Trim();

        var hasDirectory = command.Contains('/') || command.Contains('\\');
        var fileName = hasDirectory && !Path.IsPathFullyQualified(command)
            ? Path.GetFullPath(command, workingDirectory)
            : command;

        if (!OperatingSystem.IsWindows()) return (fileName, args);

        if (!hasDirectory) fileName = FindOnWindowsPath(command) ?? command;
        var extension = Path.GetExtension(fileName);
        if (!extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".bat", StringComparison.OrdinalIgnoreCase))
        {
            return (fileName, args);
        }

        foreach (var arg in args.Prepend(fileName))
        {
            if (arg.AsSpan().IndexOfAny(CmdMetaCharacters) >= 0)
                throw new InvalidOperationException($"'{arg}': cmd.exe betikleri için bu karakterler kullanılamaz.");
        }
        var wrapped = new List<string> { "/d", "/s", "/c", fileName };
        wrapped.AddRange(args);
        var comSpec = Environment.GetEnvironmentVariable("COMSPEC");
        return (string.IsNullOrWhiteSpace(comSpec) ? "cmd.exe" : comSpec, wrapped);
    }

    /// <summary>
    /// The file a command would run, for the approval dialog: a path with a directory part is resolved against the
    /// working directory, a bare name is looked up in PATH. <c>RunsProjectFile</c> is true when that file lies inside
    /// <paramref name="workspaceRoot"/>.
    /// </summary>
    public static (string Executable, bool RunsProjectFile) Describe(string command, string workspaceRoot)
    {
        command = (command ?? string.Empty).Trim();
        if (command.Length == 0) return ("(komut yok)", false);

        string? resolved;
        if (command.Contains('/') || command.Contains('\\'))
        {
            resolved = Path.GetFullPath(command, workspaceRoot);
        }
        else
        {
            resolved = OperatingSystem.IsWindows() ? FindOnWindowsPath(command) : FindOnUnixPath(command);
            if (resolved is null) return ($"{command} (PATH içinde bulunamadı)", false);
        }

        var root = Path.GetFullPath(workspaceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return (resolved, resolved.StartsWith(root, comparison));
    }

    private static string? FindOnUnixPath(string command)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var full = Path.Combine(dir, command);
                if (File.Exists(full)) return Path.GetFullPath(full);
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry.
            }
        }
        return null;
    }

    private static string? FindOnWindowsPath(string command)
    {
        var extensions = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD")
            .Split(';', StringSplitOptions.RemoveEmptyEntries);
        var candidates = Path.HasExtension(command) ? [command] : extensions.Select(e => command + e).ToArray();
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var candidate in candidates)
            {
                try
                {
                    var full = Path.Combine(dir.Trim('"'), candidate);
                    if (File.Exists(full)) return full;
                }
                catch (ArgumentException)
                {
                    // A malformed PATH entry.
                }
            }
        }
        return null;
    }
}
