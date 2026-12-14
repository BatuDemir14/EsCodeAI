using System.Text;

namespace EsCode.Infrastructure.Worktrees;

/// <summary>
/// A commit message written to a UTF-8 file (no BOM) for <c>git commit -F</c> / <c>git merge -F</c>, so a Turkish
/// message never depends on how the platform passes command-line arguments. Deleted on dispose.
/// </summary>
public sealed class CommitMessageFile : IDisposable
{
    public CommitMessageFile(string directory, string message)
    {
        Directory.CreateDirectory(directory);
        Path = System.IO.Path.Combine(directory, Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(Path, message, new UTF8Encoding(false));
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            File.Delete(Path);
        }
        catch (IOException)
        {
            // A leftover message file in our own folder is harmless.
        }
    }
}
