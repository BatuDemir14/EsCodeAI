using EsCode.Domain.Entities;

namespace EsCode.Tests.Workspaces;

/// <summary>Two throwaway project folders, "api" and "mobil", opened as one workspace.</summary>
public sealed class TwoRootWorkspace : IDisposable
{
    public string BaseDir { get; } =
        Path.Combine(Path.GetTempPath(), "EsCodeMultiRoot_" + Guid.NewGuid().ToString("N")[..10]);

    public string ApiPath { get; }
    public string MobilPath { get; }
    public Workspace Workspace { get; }

    public TwoRootWorkspace()
    {
        ApiPath = Path.Combine(BaseDir, "api");
        MobilPath = Path.Combine(BaseDir, "mobil");
        Directory.CreateDirectory(Path.Combine(ApiPath, "src"));
        Directory.CreateDirectory(MobilPath);

        Workspace = new Workspace { Name = "shop" };
        Workspace.AddRoot(ApiPath);
        Workspace.AddRoot(MobilPath);
    }

    public void Write(string root, string relativePath, string content)
    {
        var full = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(BaseDir)) Directory.Delete(BaseDir, recursive: true);
        }
        catch (IOException)
        {
            // Ignore temp cleanup lock
        }
    }
}
