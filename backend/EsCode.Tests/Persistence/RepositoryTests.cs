using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using EsCode.Infrastructure.Persistence;

namespace EsCode.Tests.Persistence;

public sealed class RepositoryTests : IDisposable
{
    private readonly TempDatabase _temp = new();
    private readonly SqliteConnectionFactory _db;

    public RepositoryTests()
    {
        _db = _temp.CreateInitialized();
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task SettingsRepository_SavesAndReadsSettings()
    {
        var repo = new SettingsRepository(_db, _temp.CreateProtector());

        var settings = await repo.GetSettingsAsync();
        settings.TerminalApprovalPolicy = "auto_build";
        settings.ActiveWorkspacePath = "/tmp/project";
        await repo.SaveSettingsAsync(settings);

        var reloaded = await new SettingsRepository(_db, _temp.CreateProtector()).GetSettingsAsync();
        Assert.Equal("auto_build", reloaded.TerminalApprovalPolicy);
        Assert.Equal("/tmp/project", reloaded.ActiveWorkspacePath);
    }

    [Fact]
    public async Task SettingsRepository_ProviderKeyIsEncryptedAtRest_KeptWhenNotResupplied_AndDeletable()
    {
        var repo = new SettingsRepository(_db, _temp.CreateProtector());
        var provider = new LlmProviderConfig { Id = "p-test", Name = "Test", BaseUrl = "http://localhost:1" };

        var saved = await repo.SaveProviderAsync(provider, "sk-test-123456789");
        Assert.NotEqual("sk-test-123456789", saved.EncryptedApiKey);
        Assert.Equal("sk-test-123456789", await repo.GetDecryptedApiKeyAsync("p-test"));

        // null key means "leave the stored key alone"
        saved.Name = "Renamed";
        await repo.SaveProviderAsync(saved, null);
        Assert.Equal("Renamed", (await repo.GetProviderAsync("p-test"))!.Name);
        Assert.Equal("sk-test-123456789", await repo.GetDecryptedApiKeyAsync("p-test"));

        await repo.DeleteProviderAsync("p-test");
        Assert.Null(await repo.GetProviderAsync("p-test"));
    }

    [Fact]
    public async Task ChatSessionRepository_StoresSessionWithMessagesInOrder_AndDeletesBoth()
    {
        var repo = new ChatSessionRepository(_db);
        var session = new ChatSession { Id = "s1", Title = "Hello", WorkspacePath = "/tmp/ws" };
        await repo.CreateOrUpdateSessionAsync(session);
        await repo.AppendMessageAsync(new ChatMessage { SessionId = "s1", Role = "user", Content = "first", CreatedAtUtc = DateTime.UtcNow.AddSeconds(-2) });
        await repo.AppendMessageAsync(new ChatMessage { SessionId = "s1", Role = "assistant", Content = "second", CreatedAtUtc = DateTime.UtcNow });

        var loaded = await repo.GetSessionAsync("s1");
        Assert.NotNull(loaded);
        Assert.Equal(new[] { "first", "second" }, loaded!.Messages.Select(m => m.Content).ToArray());

        Assert.Contains(await repo.GetSessionsAsync("/tmp/ws"), s => s.Id == "s1");
        Assert.DoesNotContain(await repo.GetSessionsAsync("/tmp/other"), s => s.Id == "s1");

        await repo.DeleteSessionAsync("s1");
        Assert.Null(await repo.GetSessionAsync("s1"));
    }

    [Fact]
    public async Task ChatSessionRepository_ApplyCompaction_FlagsMessages_AddsSummary_AndDeletesNothing()
    {
        var repo = new ChatSessionRepository(_db);
        await repo.CreateOrUpdateSessionAsync(new ChatSession { Id = "s1" });
        var start = DateTime.UtcNow.AddMinutes(-5);
        var messages = Enumerable.Range(0, 4)
            .Select(i => new ChatMessage { Id = $"m{i}", SessionId = "s1", Role = i % 2 == 0 ? "user" : "assistant", Content = $"text {i}", CreatedAtUtc = start.AddSeconds(i) })
            .ToList();
        foreach (var m in messages) await repo.AppendMessageAsync(m);

        messages[0].IsCompacted = true;
        messages[1].IsCompacted = true;
        var summary = new ChatMessage
        {
            Id = "sum",
            SessionId = "s1",
            Role = ChatMessage.SummaryRole,
            Content = "summary text",
            CompactedMessageCount = 2,
            CompactedFiles = { "a.cs" },
            CompactedAtUtc = DateTime.UtcNow,
            CreatedAtUtc = start.AddSeconds(1.5)
        };
        await repo.ApplyCompactionAsync(summary, messages.Take(2).ToList());

        var loaded = (await repo.GetSessionAsync("s1"))!.Messages;
        Assert.Equal(new[] { "m0", "m1", "sum", "m2", "m3" }, loaded.Select(m => m.Id));
        Assert.Equal(new[] { true, true, false, false, false }, loaded.Select(m => m.IsCompacted));
        Assert.Equal("text 0", loaded[0].Content);
        Assert.Equal(ChatMessage.SummaryRole, loaded[2].Role);
        Assert.Equal(2, loaded[2].CompactedMessageCount);
        Assert.Equal(new[] { "a.cs" }, loaded[2].CompactedFiles);
        Assert.NotNull(loaded[2].CompactedAtUtc);
    }

    [Fact]
    public async Task ChatSessionRepository_MessagesWrittenBeforeCompactionExisted_LoadAsNotCompacted()
    {
        var repo = new ChatSessionRepository(_db);
        await repo.CreateOrUpdateSessionAsync(new ChatSession { Id = "old" });
        using (var conn = _db.OpenConnection())
        using (var cmd = conn.CreateCommand())
        {
            // The JSON shape stored by the previous version: no compaction or context fields.
            cmd.CommandText = """
                INSERT INTO chat_messages (id, session_id, json_value, created_at)
                VALUES ('legacy', 'old', '{"id":"legacy","sessionId":"old","role":"assistant","content":"kept","modeId":"agent","toolCalls":[],"createdDiffs":[],"contextReferences":[],"promptTokens":10,"completionTokens":5,"createdAtUtc":"2026-01-01T00:00:00Z"}', '2026-01-01T00:00:00.0000000Z');
                """;
            cmd.ExecuteNonQuery();
        }

        var message = Assert.Single((await repo.GetSessionAsync("old"))!.Messages);

        Assert.Equal("kept", message.Content);
        Assert.False(message.IsCompacted);
        Assert.Equal(0, message.CompactedMessageCount);
        Assert.Empty(message.CompactedFiles);
        Assert.Null(message.ContextUsedTokens);
    }

    [Fact]
    public async Task AuditLogRepository_ReturnsNewestFirst_AndHonoursLimit()
    {
        var repo = new AuditLogRepository(_db);
        for (var i = 0; i < 5; i++)
        {
            await repo.LogAsync(new AuditLogEntry
            {
                Category = "Test",
                Action = $"a{i}",
                TimestampUtc = DateTime.UtcNow.AddMinutes(i)
            });
        }

        var recent = await repo.GetRecentLogsAsync(3);
        Assert.Equal(new[] { "a4", "a3", "a2" }, recent.Select(l => l.Action).ToArray());
    }

    [Fact]
    public async Task CustomizationRepository_RoundTripsRulesAndMcpServers()
    {
        var repo = new CustomizationRepository(_db);

        var rule = await repo.SaveRuleAsync(new CustomRule { Name = "No tabs", Content = "Use spaces" });
        Assert.Contains(await repo.GetRulesAsync(), r => r.Id == rule.Id && r.Content == "Use spaces");
        await repo.DeleteRuleAsync(rule.Id);
        Assert.DoesNotContain(await repo.GetRulesAsync(), r => r.Id == rule.Id);

        var server = await repo.SaveMcpServerAsync(new McpServerConfig { Id = "mcp-files", Name = "files", Command = "npx", Args = ["files"] });
        Assert.Contains(await repo.GetMcpServersAsync(), s => s.Id == server.Id && s.Command == "npx" && s.Args.SequenceEqual(new[] { "files" }));
        await repo.DeleteMcpServerAsync(server.Id);
        Assert.DoesNotContain(await repo.GetMcpServersAsync(), s => s.Id == server.Id);
    }

    [Fact]
    public void AgentJobRepository_UpsertsAndLoadsNewestFirst()
    {
        var repo = new AgentJobRepository(_db);
        var older = new AgentJob { Id = "j-old", Name = "old", StartedAtUtc = DateTime.UtcNow.AddHours(-1) };
        var newer = new AgentJob { Id = "j-new", Name = "new", StartedAtUtc = DateTime.UtcNow };
        repo.UpsertJob(older);
        repo.UpsertJob(newer);

        newer.Status = AgentTaskStatus.Completed;
        repo.UpsertJob(newer);

        var jobs = repo.LoadRecentJobs(10);
        Assert.Equal(new[] { "j-new", "j-old" }, jobs.Select(j => j.Id).ToArray());
        Assert.Equal(AgentTaskStatus.Completed, jobs[0].Status);
    }

    [Fact]
    public async Task CustomModeRepository_SavesLoadsAndDeletes()
    {
        var repo = new CustomModeRepository(_db);
        var mode = new ModeProfile { Id = "reviewer", Name = "Reviewer" };

        await repo.SaveCustomModeRowAsync(mode);
        Assert.Contains(await repo.LoadCustomModesAsync(), m => m.Id == "reviewer" && m.Name == "Reviewer");

        await repo.DeleteCustomModeRowAsync("reviewer");
        Assert.DoesNotContain(await repo.LoadCustomModesAsync(), m => m.Id == "reviewer");
    }
}
