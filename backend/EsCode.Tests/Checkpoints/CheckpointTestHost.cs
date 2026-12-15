using System.Security.Cryptography;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure;
using EsCode.Infrastructure.Checkpoints;
using EsCode.Tests.Agent;
using EsCode.Tests.Git;
using Microsoft.Extensions.DependencyInjection;

namespace EsCode.Tests.Checkpoints;

/// <summary>
/// The real services over a temp database, temp workspace folders and a temp checkpoint store. Nothing here
/// can reach the user's application data: the store root is always inside <see cref="TempDir"/>.
/// </summary>
public sealed class CheckpointTestHost : IDisposable
{
    private readonly ServiceProvider _provider;

    public string TempDir { get; }
    public string Workspace { get; }
    public string CheckpointDirectory { get; }
    public AgentTestHost.ScriptedLlm Llm { get; } = new();

    public CheckpointTestHost(
        string gitExecutable = "git",
        long maxFileBytes = CheckpointStoreOptions.DefaultMaxFileBytes,
        Action<string>? beforeApplyFile = null,
        Func<ILlmClient, ILlmClient>? wrapLlm = null)
    {
        ILlmClient llm = wrapLlm?.Invoke(Llm) ?? Llm;
        // Resolved so that paths compare equal to what Git and the store report (macOS: /var -> /private/var).
        var tempRoot = EsCode.Application.Services.Rules.WorkspacePathGuard.ResolveRealPath(Path.GetTempPath()) ?? Path.GetTempPath();
        TempDir = Path.Combine(tempRoot, "EsCodeCheckpoint_" + Guid.NewGuid().ToString("N")[..10]);
        Workspace = Path.Combine(TempDir, "ws");
        CheckpointDirectory = Path.Combine(TempDir, "store");
        Directory.CreateDirectory(Workspace);

        var services = new ServiceCollection();
        services.AddEsCodeCore(Path.Combine(TempDir, "state.db"));
        services.AddSingleton(EsCode.Infrastructure.LanguageServers.LanguageServerOptions.Disabled);
        services.AddSingleton(new CheckpointStoreOptions
        {
            RootDirectory = CheckpointDirectory,
            GitExecutable = gitExecutable,
            MaxFileBytes = maxFileBytes,
            BeforeApplyFile = beforeApplyFile
        });
        services.AddSingleton(llm);
        services.AddSingleton<ILlmClientFactory>(new SingleClientFactory(llm));
        _provider = services.BuildServiceProvider();
    }

    public T Get<T>() where T : notnull => _provider.GetRequiredService<T>();
    public ICheckpointService Checkpoints => Get<ICheckpointService>();

    public string NewRoot(string name)
    {
        var path = Path.Combine(TempDir, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public static string PathIn(string root, string relativePath) =>
        Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));

    public void Write(string relativePath, string content, string? root = null) =>
        WriteBytes(relativePath, System.Text.Encoding.UTF8.GetBytes(content), root);

    public void WriteBytes(string relativePath, byte[] content, string? root = null)
    {
        var full = PathIn(root ?? Workspace, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
    }

    public string Read(string relativePath, string? root = null) => File.ReadAllText(PathIn(root ?? Workspace, relativePath));
    public bool Exists(string relativePath, string? root = null) => File.Exists(PathIn(root ?? Workspace, relativePath));
    public void Delete(string relativePath, string? root = null) => File.Delete(PathIn(root ?? Workspace, relativePath));

    /// <summary>A session bound to one folder (no stored workspace), like a client that sends a plain path.</summary>
    public async Task<ChatSession> CreateSessionAsync(string sessionId, string? root = null)
    {
        var session = new ChatSession { Id = sessionId, WorkspacePath = root ?? Workspace };
        await Get<IChatRepository>().CreateOrUpdateSessionAsync(session);
        return session;
    }

    /// <summary>A session bound to a stored workspace with the given roots.</summary>
    public async Task<(ChatSession Session, Workspace Workspace)> CreateWorkspaceSessionAsync(string sessionId, params string[] roots)
    {
        var workspace = await Get<IWorkspaceRepository>().CreateAsync("test-" + sessionId, roots);
        var session = new ChatSession { Id = sessionId, WorkspacePath = roots[0], WorkspaceId = workspace.Id };
        await Get<IChatRepository>().CreateOrUpdateSessionAsync(session);
        return (session, workspace);
    }

    /// <summary>Takes the snapshot a turn takes before processing a user message.</summary>
    public async Task<Checkpoint> CaptureAsync(string sessionId, Workspace? workspace = null, string? messageId = null)
    {
        var result = await Checkpoints.CaptureForTurnAsync(
            sessionId, messageId ?? Guid.NewGuid().ToString("N"), workspace ?? Domain.Entities.Workspace.SingleRoot(Workspace));
        Assert.True(result.Checkpoint is not null, "Snapshot failed: " + result.Notice);
        return result.Checkpoint!;
    }

    public async Task<ChatMessage> AddMessageAsync(string sessionId, string role, string content, string? id = null)
    {
        var message = new ChatMessage { SessionId = sessionId, Role = role, Content = content, CreatedAtUtc = DateTime.UtcNow };
        if (id is not null) message.Id = id;
        await Get<IChatRepository>().AppendMessageAsync(message);
        await Task.Delay(2);
        return message;
    }

    /// <summary>Runs a whole chat turn through the real orchestrator against a folder.</summary>
    public async Task<List<AgentStreamEvent>> RunTurnAsync(string sessionId, string prompt, string? root = null)
    {
        var events = new List<AgentStreamEvent>();
        await foreach (var evt in Get<IAgentOrchestrator>().RunChatTurnAsync(new ChatTurnRequest(
            sessionId, prompt, "agent", "local-lmstudio", "mock-model", root ?? Workspace)))
        {
            events.Add(evt);
        }
        return events;
    }

    public string ShadowGitDir(string? root = null) =>
        Get<ShadowRepositoryFactory>().TryOpen(root ?? Workspace, out _)!.GitDir;

    /// <summary>Runs a read-only Git command against the shadow repository of a root, from the temp directory.</summary>
    public string ShadowGit(string? root, params string[] arguments) =>
        GitTestRepos.Git(TempDir, ["--git-dir=" + ShadowGitDir(root), .. arguments]);

    /// <summary>Paths stored in a snapshot commit.</summary>
    public string[] SnapshotPaths(string commit, string? root = null) =>
        ShadowGit(root, "-c", "core.quotePath=false", "ls-tree", "-r", "--name-only", commit)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Every file below a folder with a hash of its bytes (a symbolic link: its target text), keyed by a
    /// forward-slash relative path. Two equal maps mean the folders are byte-identical.
    /// </summary>
    public static SortedDictionary<string, string> HashTree(string directory)
    {
        var map = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Walk(directory, string.Empty, map);
        return map;
    }

    private static void Walk(string directory, string prefix, SortedDictionary<string, string> map)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            var relative = prefix + Path.GetFileName(entry);
            var info = new FileInfo(entry);
            if (info.LinkTarget is not null)
            {
                map[relative] = "link:" + info.LinkTarget;
            }
            else if (Directory.Exists(entry))
            {
                map[relative + "/"] = "dir";
                Walk(entry, relative + "/", map);
            }
            else
            {
                map[relative] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry)));
            }
        }
    }

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        CheckpointTestSupport.DeleteDirectory(TempDir);
    }

    private sealed class SingleClientFactory(ILlmClient client) : ILlmClientFactory
    {
        public ILlmClient CreateClient(LlmProviderKind kind) => client;
    }
}
