using System.Security.Cryptography;
using System.Text.RegularExpressions;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Infrastructure;
using EsCode.Infrastructure.LanguageServers;
using EsCode.Tests.Agent;
using EsCode.Tests.Agent.Regression;
using EsCode.Tests.Git;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EsCode.Tests.BackgroundJobs;

/// <summary>
/// Real services over a throwaway data directory and a throwaway Git repository (repo-local identity, no autocrlf),
/// with a model that answers by a function of the request. <see cref="Restart"/> builds a new container over the
/// same data, as an app restart would. Nothing here touches the user's data or repositories.
/// </summary>
public sealed class BackgroundJobTestHost : IDisposable
{
    private readonly ILlmClient _llm;
    private readonly BackgroundJobOptions _options;
    private ServiceProvider _provider;

    public BackgroundJobTestHost(ILlmClient? llm = null, BackgroundJobOptions? options = null)
    {
        BaseDir = Path.Combine(Path.GetTempPath(), "EsCodeBgJobs_" + Guid.NewGuid().ToString("N")[..10]);
        DataDir = Path.Combine(BaseDir, "data");
        Repo = Path.Combine(BaseDir, "repo");
        Directory.CreateDirectory(DataDir);
        InitRepo(Repo);
        _llm = llm ?? WriterLlm(Repo);
        _options = options ?? new BackgroundJobOptions();
        _provider = Build();
    }

    public string BaseDir { get; }
    public string DataDir { get; }
    public string Repo { get; }

    public T Get<T>() where T : notnull => _provider.GetRequiredService<T>();

    public IBackgroundJobService Jobs => Get<IBackgroundJobService>();

    /// <summary>
    /// Stands in for the user and approves every question of every job once, until disposed: commands that are not
    /// provably safe are asked even under auto_all (issue #52).
    /// </summary>
    public IDisposable ApproveEverything()
    {
        var cts = new CancellationTokenSource();
        var manager = Get<IMultiAgentManager>();
        var approvals = Get<ITerminalApprovalService>();
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                foreach (var job in manager.GetJobs())
                {
                    if (job.PendingApproval is { } pending) approvals.ResolveApproval(pending.ApprovalId, TerminalApprovalDecision.ApproveOnce);
                }
                try
                {
                    await Task.Delay(50, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        });
        return cts;
    }

    /// <summary>A new container over the same database and data directory (the app restarted).</summary>
    public void Restart()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _provider = Build();
    }

    public async Task<Workspace> CreateWorkspaceAsync(params string[] roots) =>
        await Get<IWorkspaceRepository>().CreateAsync("proje", roots.Length == 0 ? [Repo] : roots);

    public async Task UpdateSettingsAsync(Action<AppSettings> change)
    {
        var settings = await Get<ISettingsService>().GetSettingsAsync();
        change(settings);
        await Get<ISettingsService>().SaveSettingsAsync(settings);
    }

    /// <summary>Starts a job and returns it; fails the test when the start was refused.</summary>
    public async Task<AgentJob> StartAsync(string prompt, Workspace workspace, string? rootId = null)
    {
        var result = await Jobs.StartAsync(new BackgroundJobRequest(prompt, "agent", "local-lmstudio", "mock-model", workspace.Id, rootId));
        Assert.True(result.Success, result.Message);
        return result.Job!;
    }

    public async Task<AgentJob> RunToEndAsync(string prompt, Workspace workspace)
    {
        var job = await StartAsync(prompt, workspace);
        await WaitOrExplainAsync(job, TimeSpan.FromMinutes(2));
        return job;
    }

    /// <summary>Waits for the job; on timeout fails with its status, pending question and last log lines.</summary>
    public async Task WaitOrExplainAsync(AgentJob job, TimeSpan timeout)
    {
        try
        {
            await Jobs.WaitForJobAsync(job.Id).WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            var pending = job.PendingApproval is { } p ? $"; waiting on {p.Kind} '{p.Command}' ({p.Reason})" : string.Empty;
            Assert.Fail($"Job did not end within {timeout}: status {job.Status}{pending}.\n" + string.Join("\n", job.Logs.TakeLast(15)));
        }
    }

    public static string Git(string folder, params string[] arguments) => GitTestRepos.Git(folder, arguments);

    public static void InitRepo(string folder)
    {
        Directory.CreateDirectory(folder);
        Git(folder, "init");
        Git(folder, "symbolic-ref", "HEAD", "refs/heads/main");
        Git(folder, "config", "user.email", "test@example.invalid");
        Git(folder, "config", "user.name", "EsCode Test");
        Git(folder, "config", "commit.gpgsign", "false");
        Git(folder, "config", "core.autocrlf", "false");
        File.WriteAllText(Path.Combine(folder, "shared.txt"), "base\n");
        File.WriteAllText(Path.Combine(folder, "readme.md"), "proje\n");
        Git(folder, "add", "-A");
        Git(folder, "commit", "-m", "initial");
    }

    public void Write(string relativePath, string content, string? root = null)
    {
        var full = Path.Combine(root ?? Repo, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    /// <summary>
    /// The user's branch, index and working tree: hashes of every file outside <c>.git</c>, of <c>.git/HEAD</c>,
    /// <c>.git/index</c> and <c>.git/config</c>, the commit HEAD points at and <c>git status</c>.
    /// </summary>
    /// <param name="indexEntries">Compare the index by its entries (<c>git ls-files --stage</c>) instead of its bytes: an
    /// aborted merge writes the same entries back with new file-system timestamps.</param>
    public static SortedDictionary<string, string> Snapshot(string repo, bool indexEntries = false)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(repo, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(repo, file).Replace('\\', '/');
            if (relative.StartsWith(".git/", StringComparison.Ordinal) &&
                relative is not (".git/HEAD" or ".git/index" or ".git/config"))
            {
                continue;
            }
            result[relative] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        }
        if (indexEntries) result[".git/index"] = Git(repo, "ls-files", "--stage");
        result["@HEAD"] = Git(repo, "rev-parse", "HEAD");
        result["@branch"] = Git(repo, "symbolic-ref", "HEAD");
        result["@status"] = Git(repo, "status", "--porcelain=v1", "--untracked-files=all");
        return result;
    }

    /// <summary>
    /// A model that, for a prompt containing <c>WRITE &lt;path&gt; &lt;content&gt;</c>, writes that file on its first call and
    /// then answers; any other prompt is answered at once. A file that already exists in <paramref name="repo"/> (and so
    /// in the job's worktree) is changed with edit_file, since write_file only creates new files (issue #52).
    /// </summary>
    public static FuncLlm WriterLlm(string? repo = null)
    {
        FuncLlm? llm = null;
        llm = new FuncLlm((_, request) =>
        {
            var prompt = string.Join("\n", request.Messages.Where(m => m.Role == "user").Select(m => m.Content));
            var write = Regex.Match(prompt, @"WRITE (\S+) (\S+)");
            var answered = request.Messages.Any(m => m.Role == "tool");
            if (!write.Success || answered) return FuncLlm.Text("Tamamlandı.");
            var existing = repo is null ? null : Path.Combine(repo, write.Groups[1].Value);
            if (existing is not null && File.Exists(existing))
            {
                return llm!.Calls(("edit_file", System.Text.Json.JsonSerializer.Serialize(new
                {
                    path = write.Groups[1].Value,
                    target = File.ReadAllText(existing).TrimEnd('\n', '\r'),
                    replacement = write.Groups[2].Value
                })));
            }
            return llm!.Calls(("write_file", System.Text.Json.JsonSerializer.Serialize(new
            {
                path = write.Groups[1].Value,
                content = write.Groups[2].Value + "\n"
            })));
        });
        return llm;
    }

    private ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(DataDir, "state.db"));
        services.AddSingleton(LanguageServerOptions.Disabled);
        services.AddSingleton(_llm);
        services.AddSingleton<ILlmClientFactory>(new FixedLlmFactory(_llm));
        services.AddSingleton<ICodeVerificationService>(new AgentTestHost.ScriptedVerifier());
        services.RemoveAll<BackgroundJobOptions>();
        services.AddSingleton(_options);
        return services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (!Directory.Exists(BaseDir)) return;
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

    private sealed class FixedLlmFactory(ILlmClient client) : ILlmClientFactory
    {
        public ILlmClient CreateClient(Domain.Enums.LlmProviderKind kind) => client;
    }
}
