namespace EsCode.Benchmarks.Verification;

/// <summary>
/// Deletes a directory tree without ever following a symbolic link or junction: a link is removed as a link,
/// its target is left alone.
/// </summary>
public static class SafeDelete
{
    public static void DeleteTree(string directory)
    {
        if (DirectoryCopy.IsLink(directory))
        {
            RemoveLink(directory);
            return;
        }
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            if (DirectoryCopy.IsLink(entry))
            {
                RemoveLink(entry);
            }
            else if (Directory.Exists(entry))
            {
                DeleteTree(entry);
            }
            else
            {
                File.SetAttributes(entry, FileAttributes.Normal);
                File.Delete(entry);
            }
        }

        Directory.Delete(directory, recursive: false);
    }

    private static void RemoveLink(string path)
    {
        // A directory link is removed with Directory.Delete (non-recursive), a file link with File.Delete.
        if (Directory.Exists(path) || (File.GetAttributes(path) & FileAttributes.Directory) != 0)
        {
            Directory.Delete(path, recursive: false);
        }
        else
        {
            File.Delete(path);
        }
    }
}
