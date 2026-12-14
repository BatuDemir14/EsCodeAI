namespace EsCode.Benchmarks.Verification;

/// <summary>Recursive directory copy used for starter files, hidden verification files and kept workspaces.</summary>
public static class DirectoryCopy
{
    public static void Copy(string source, string destination, Func<string, bool>? skipDirectory = null)
    {
        Directory.CreateDirectory(destination);
        if (!Directory.Exists(source))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            var name = Path.GetFileName(directory);
            if (skipDirectory?.Invoke(name) == true)
            {
                continue;
            }
            Copy(directory, Path.Combine(destination, name), skipDirectory);
        }
    }
}
