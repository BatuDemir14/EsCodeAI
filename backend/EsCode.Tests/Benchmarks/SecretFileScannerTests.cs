namespace EsCode.Tests.Benchmarks;

public sealed class SecretFileScannerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "escode-scan-" + Guid.NewGuid().ToString("N"));

    public SecretFileScannerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void FindsTheSecretInLatin1AndUtf16Files()
    {
        File.WriteAllText(Path.Combine(_dir, "a.txt"), "x sk-secret y", System.Text.Encoding.Latin1);
        File.WriteAllText(Path.Combine(_dir, "b.txt"), "sk-secret", System.Text.Encoding.Unicode);
        File.WriteAllText(Path.Combine(_dir, "c.txt"), "nothing");

        var found = SecretFileScanner.FilesContaining(_dir, "sk-secret");

        Assert.Equal(new[] { "a.txt", "b.txt" }, found.Order());
    }

    [Fact]
    public void AFileThatDisappearedAfterEnumeration_IsSkipped()
    {
        // What SQLite's escode_state.db-wal / -shm do on Windows between enumeration and open.
        var present = Path.Combine(_dir, "escode_state.db");
        File.WriteAllText(present, "sk-secret");
        var gone = Path.Combine(_dir, "escode_state.db-wal");

        var found = SecretFileScanner.FilesContaining(new[] { gone, present, Path.Combine(_dir, "missing", "x") }, "sk-secret");

        Assert.Equal(new[] { "escode_state.db" }, found);
    }

    [Fact]
    public void TheSharedMemoryIndex_IsNotRead()
    {
        File.WriteAllText(Path.Combine(_dir, "escode_state.db-shm"), "sk-secret");

        Assert.Empty(SecretFileScanner.FilesContaining(_dir, "sk-secret"));
    }
}
