namespace EsCode.Tests.Benchmarks;

/// <summary>
/// Finds files under a directory that contain a secret (as Latin-1 or UTF-16 text). Tolerates files that disappear
/// or are briefly locked while it scans: SQLite's WAL side files (<c>-wal</c>, <c>-shm</c>) come and go as
/// connections close, and on Windows a file that was enumerated can be gone (FileNotFoundException) or still
/// held (sharing violation) when it is opened. A file that vanished had its content checkpointed into the
/// database file, which is scanned as well; <c>-shm</c> is the shared-memory index and holds no row data.
/// </summary>
internal static class SecretFileScanner
{
    private const int LockedRetries = 10;

    public static List<string> FilesContaining(string directory, string text)
        => Directory.Exists(directory)
            ? FilesContaining(Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories), text)
            : [];

    public static List<string> FilesContaining(IEnumerable<string> files, string text)
    {
        var found = new List<string>();
        foreach (var file in files)
        {
            if (file.EndsWith("-shm", StringComparison.OrdinalIgnoreCase)) continue;
            var bytes = TryRead(file);
            if (bytes is null) continue;

            if (System.Text.Encoding.Latin1.GetString(bytes).Contains(text, StringComparison.Ordinal) ||
                System.Text.Encoding.Unicode.GetString(bytes).Contains(text, StringComparison.Ordinal))
            {
                found.Add(Path.GetFileName(file));
            }
        }
        return found;
    }

    /// <summary>The file's bytes, or null when it no longer exists. Retries a file that is locked for a moment.</summary>
    private static byte[]? TryRead(string file)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                return bytes;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
            catch (IOException) when (attempt < LockedRetries)
            {
                Thread.Sleep(100);
            }
        }
    }
}
