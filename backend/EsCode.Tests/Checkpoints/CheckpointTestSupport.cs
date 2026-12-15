namespace EsCode.Tests.Checkpoints;

public static class CheckpointTestSupport
{
    /// <summary>Deletes a temp folder that may hold Git objects (read-only files, which block deletion on Windows).</summary>
    public static void DeleteDirectory(string directory)
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            foreach (var file in Directory.EnumerateFiles(directory, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            }))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // Ignore temp cleanup lock
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore temp cleanup lock
        }
    }
}
