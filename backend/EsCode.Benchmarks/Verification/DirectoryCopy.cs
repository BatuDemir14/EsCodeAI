namespace EsCode.Benchmarks.Verification;

/// <summary>
/// Recursive directory copy used for starter files, hidden verification files and kept workspaces. Symbolic
/// links and junctions are never followed or copied: a link the agent's code created inside its workspace
/// must not pull files from elsewhere into the output directory.
/// </summary>
public static class DirectoryCopy
{
    public static void Copy(string source, string destination, Func<string, bool>? skipDirectory = null)
    {
        Directory.CreateDirectory(destination);
        if (!Directory.Exists(source) || IsLink(source))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(source))
        {
            if (!IsLink(file))
            {
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
            }
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            var name = Path.GetFileName(directory);
            if (IsLink(directory) || skipDirectory?.Invoke(name) == true)
            {
                continue;
            }
            Copy(directory, Path.Combine(destination, name), skipDirectory);
        }
    }

    /// <summary>True for a symbolic link, a junction or any other reparse point.</summary>
    public static bool IsLink(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
