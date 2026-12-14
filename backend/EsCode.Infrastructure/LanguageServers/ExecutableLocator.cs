namespace EsCode.Infrastructure.LanguageServers;

/// <summary>
/// Finds a server executable on PATH and in the folders global tools install to (an app started from the
/// desktop often gets a shorter PATH than a terminal). Never looks inside a workspace, so a project cannot
/// supply its own "language server" binary.
/// </summary>
public static class ExecutableLocator
{
    public static string? Find(string command, IReadOnlyList<string>? extraDirectories = null)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        if (Path.IsPathRooted(command)) return File.Exists(command) ? command : null;

        var directories = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(extraDirectories ?? WellKnownDirectories());
        var names = OperatingSystem.IsWindows() ? WindowsNames(command) : [command];

        foreach (var directory in directories)
        {
            foreach (var name in names)
            {
                string candidate;
                try
                {
                    candidate = Path.Combine(directory, name);
                }
                catch (ArgumentException)
                {
                    continue;
                }
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    private static IEnumerable<string> WellKnownDirectories()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home))
        {
            yield return Path.Combine(home, ".dotnet", "tools");
        }
        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData)) yield return Path.Combine(appData, "npm");
        }
        else
        {
            yield return "/usr/local/bin";
            yield return "/opt/homebrew/bin";
        }
    }

    private static string[] WindowsNames(string command) =>
        Path.HasExtension(command) ? [command] : [command + ".exe", command + ".cmd", command + ".bat", command];
}
