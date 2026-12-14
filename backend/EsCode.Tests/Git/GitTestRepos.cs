using System.Diagnostics;
using EsCode.Domain.Entities;

namespace EsCode.Tests.Git;

/// <summary>
/// Three throwaway project folders: "api" and "mobil" are separate Git repositories with one commit each,
/// "docs" is a plain folder.
/// </summary>
public sealed class GitTestRepos : IDisposable
{
    public string BaseDir { get; } =
        Path.Combine(Path.GetTempPath(), "EsCodeGitRoots_" + Guid.NewGuid().ToString("N")[..10]);

    public string ApiPath { get; }
    public string MobilPath { get; }
    public string DocsPath { get; }
    public Workspace Workspace { get; }

    public GitTestRepos()
    {
        ApiPath = Path.Combine(BaseDir, "api");
        MobilPath = Path.Combine(BaseDir, "mobil");
        DocsPath = Path.Combine(BaseDir, "docs");

        InitRepo(ApiPath, "main", "api.txt", "api v1\n");
        InitRepo(MobilPath, "develop", "mobil.txt", "mobil v1\n");
        Directory.CreateDirectory(DocsPath);
        File.WriteAllText(Path.Combine(DocsPath, "readme.md"), "docs\n");

        Workspace = new Workspace { Name = "shop" };
        Workspace.AddRoot(ApiPath);
        Workspace.AddRoot(MobilPath);
        Workspace.AddRoot(DocsPath);
    }

    public void Write(string root, string relativePath, string content)
    {
        var full = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    /// <summary>Runs git in <paramref name="folder"/> and returns its trimmed standard output; throws when git fails.</summary>
    public static string Git(string folder, params string[] arguments)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            // Git writes UTF-8; without this Windows decodes it with the console code page (CP437: "ı" becomes "─▒").
            StandardOutputEncoding = new System.Text.UTF8Encoding(false),
            StandardErrorEncoding = new System.Text.UTF8Encoding(false)
        };
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("git could not be started.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed in {folder}: {stderr}");
        }
        return stdout.Trim();
    }

    /// <summary>Like <see cref="Git"/>, but returns null instead of throwing when git fails.</summary>
    public static string? TryGit(string folder, params string[] arguments)
    {
        try
        {
            return Git(folder, arguments);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static void InitRepo(string folder, string branch, string fileName, string content)
    {
        Directory.CreateDirectory(folder);
        Git(folder, "init");
        Git(folder, "symbolic-ref", "HEAD", $"refs/heads/{branch}");
        // Repo-local identity: the test must not depend on (or change) the machine's git configuration.
        Git(folder, "config", "user.email", "test@example.invalid");
        Git(folder, "config", "user.name", "EsCode Test");
        Git(folder, "config", "commit.gpgsign", "false");
        Git(folder, "config", "core.autocrlf", "false");
        File.WriteAllText(Path.Combine(folder, fileName), content);
        Git(folder, "add", "-A");
        Git(folder, "commit", "-m", "initial");
    }

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(BaseDir)) return;
            // Git marks object files read-only; clear that first or the delete fails on Windows.
            foreach (var file in Directory.EnumerateFiles(BaseDir, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            Directory.Delete(BaseDir, recursive: true);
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
