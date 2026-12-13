using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

public sealed class SqliteStorageContext :
    ISettingsService,
    IChatRepository,
    IAuditRepository,
    IRulesSkillsService,
    IAgentJobRepository
{
    private readonly string _connectionString;
    private readonly ISecretProtector _secretProtector;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public string DatabasePath { get; }

    public SqliteStorageContext(ISecretProtector secretProtector, string? customDatabasePath = null)
    {
        _secretProtector = secretProtector;
        if (!string.IsNullOrWhiteSpace(customDatabasePath))
        {
            DatabasePath = customDatabasePath;
        }
        else
        {
            var appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "EsCode");
            Directory.CreateDirectory(appData);
            DatabasePath = Path.Combine(appData, "escode_state.db");
        }

        var dir = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true
        }.ToString();

        InitializeSchemaAndSeed();
    }

    public SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    private void InitializeSchemaAndSeed()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS kv_store (
                key TEXT PRIMARY KEY,
                json_value TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS llm_providers (
                id TEXT PRIMARY KEY,
                json_value TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS custom_modes (
                id TEXT PRIMARY KEY,
                json_value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS chat_sessions (
                id TEXT PRIMARY KEY,
                workspace_path TEXT NOT NULL,
                title TEXT NOT NULL,
                active_mode_id TEXT NOT NULL,
                provider_id TEXT,
                model_id TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS chat_messages (
                id TEXT PRIMARY KEY,
                session_id TEXT NOT NULL,
                json_value TEXT NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_chat_messages_session ON chat_messages(session_id, created_at);
            CREATE TABLE IF NOT EXISTS agent_jobs (
                id TEXT PRIMARY KEY,
                started_at TEXT NOT NULL,
                json_value TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_agent_jobs_started ON agent_jobs(started_at DESC);
            CREATE TABLE IF NOT EXISTS pending_diffs (
                id TEXT PRIMARY KEY,
                workspace_path TEXT NOT NULL,
                relative_path TEXT NOT NULL,
                status INTEGER NOT NULL,
                json_value TEXT NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS rules (
                id TEXT PRIMARY KEY,
                json_value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS skills (
                id TEXT PRIMARY KEY,
                json_value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS mcp_servers (
                id TEXT PRIMARY KEY,
                json_value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS audit_logs (
                id TEXT PRIMARY KEY,
                timestamp_utc TEXT NOT NULL,
                json_value TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();

        SeedDefaultsIfEmpty(conn);
    }

    private void SeedDefaultsIfEmpty(SqliteConnection conn)
    {
        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM llm_providers;";
        var count = Convert.ToInt32(checkCmd.ExecuteScalar());
        if (count == 0)
        {
            var defaultProviders = new List<LlmProviderConfig>
            {
                new()
                {
                    Id = "local-lmstudio",
                    Name = "LM Studio (Local Server)",
                    Kind = LlmProviderKind.OpenAiCompatible,
                    BaseUrl = "http://127.0.0.1:1234/v1",
                    IsLocal = true,
                    IsEnabled = true,
                    DefaultModel = "google/gemma-4-12b-qat",
                    Models = new List<LlmModelInfo>
                    {
                        new()
                        {
                            Id = "google/gemma-4-12b-qat",
                            DisplayName = "Gemma 4 12B QAT (LM Studio)",
                            ProviderId = "local-lmstudio",
                            ContextWindow = 32768,
                            MaxOutputTokens = 8192,
                            SupportsTools = true,
                            SupportsStreaming = true
                        }
                    }
                },
                new()
                {
                    Id = "local-ollama",
                    Name = "Ollama (Local)",
                    Kind = LlmProviderKind.OpenAiCompatible,
                    BaseUrl = "http://127.0.0.1:11434/v1",
                    IsLocal = true,
                    IsEnabled = true,
                    DefaultModel = "qwen2.5-coder:7b",
                    Models = new List<LlmModelInfo>
                    {
                        new()
                        {
                            Id = "qwen2.5-coder:7b",
                            DisplayName = "Qwen 2.5 Coder 7B (Ollama)",
                            ProviderId = "local-ollama",
                            ContextWindow = 32768,
                            MaxOutputTokens = 4096
                        }
                    }
                },
                new()
                {
                    Id = "cloud-openai",
                    Name = "OpenAI / OpenRouter / Custom API",
                    Kind = LlmProviderKind.OpenAiCompatible,
                    BaseUrl = "https://api.openai.com/v1",
                    IsLocal = false,
                    IsEnabled = true,
                    DefaultModel = "gpt-4.1",
                    Models = new List<LlmModelInfo>
                    {
                        new()
                        {
                            Id = "gpt-4.1",
                            DisplayName = "GPT-4.1",
                            ProviderId = "cloud-openai",
                            ContextWindow = 128000,
                            MaxOutputTokens = 8192
                        },
                        new()
                        {
                            Id = "gpt-4o-mini",
                            DisplayName = "GPT-4o Mini",
                            ProviderId = "cloud-openai",
                            ContextWindow = 128000,
                            MaxOutputTokens = 4096
                        }
                    }
                },
                new()
                {
                    Id = "cloud-anthropic",
                    Name = "Anthropic Claude API",
                    Kind = LlmProviderKind.Anthropic,
                    BaseUrl = "https://api.anthropic.com",
                    IsLocal = false,
                    IsEnabled = true,
                    DefaultModel = "claude-sonnet-4-5",
                    Models = new List<LlmModelInfo>
                    {
                        new()
                        {
                            Id = "claude-sonnet-4-5",
                            DisplayName = "Claude Sonnet 4.5",
                            ProviderId = "cloud-anthropic",
                            ContextWindow = 200000,
                            MaxOutputTokens = 8192
                        }
                    }
                }
            };

            foreach (var p in defaultProviders)
            {
                UpsertRow(conn, "llm_providers", p.Id, p, hasTimestamp: true);
            }
        }

        using var checkRules = conn.CreateCommand();
        checkRules.CommandText = "SELECT COUNT(*) FROM rules;";
        if (Convert.ToInt32(checkRules.ExecuteScalar()) == 0)
        {
            var defaultRule = new CustomRule
            {
                Id = "rule-solid",
                Name = "SOLID & Production Code Standard",
                Scope = "global",
                IsEnabled = true,
                Content = "Follow SOLID principles, separate concerns cleanly, handle errors explicitly, and always produce complete runnable code without placeholder stubs."
            };
            UpsertRow(conn, "rules", defaultRule.Id, defaultRule, hasTimestamp: false);
        }

        using var checkSkills = conn.CreateCommand();
        checkSkills.CommandText = "SELECT COUNT(*) FROM skills;";
        if (Convert.ToInt32(checkSkills.ExecuteScalar()) == 0)
        {
            var skills = new List<AgentSkill>
            {
                new()
                {
                    Id = "skill-solid-api",
                    SlashCommand = "solid-api",
                    Name = "SOLID Backend API Architect",
                    Description = "Designs & implements layered Clean Architecture endpoints with DTOs, validation, and DI.",
                    InstructionsMarkdown = "1. Separate Domain, Application contracts, Infrastructure implementation, and API controller.\n2. Inject interfaces via constructor DI.\n3. Add input validation and clear HTTP status codes."
                },
                new()
                {
                    Id = "skill-unit-test",
                    SlashCommand = "unit-test",
                    Name = "Automated Unit Test Generator",
                    Description = "Generates positive, negative, and edge-case tests and verifies them.",
                    InstructionsMarkdown = "1. Cover happy path, boundary conditions, and failure/security cases.\n2. Keep tests deterministic and isolated.\n3. Run test suite via terminal tool if permitted."
                },
                new()
                {
                    Id = "skill-review",
                    SlashCommand = "code-review",
                    Name = "Deep Security & SOLID Code Review",
                    Description = "Audits changed files for bugs, security risks, race conditions, and SOLID violations.",
                    InstructionsMarkdown = "1. Inspect `git_status` and `git_diff`.\n2. Report findings ordered by severity (Critical, High, Medium, Low) with exact file & line fixes."
                }
            };
            foreach (var s in skills)
            {
                UpsertRow(conn, "skills", s.Id, s, hasTimestamp: false);
            }
        }
    }

    private static void UpsertRow<T>(SqliteConnection conn, string table, string id, T entity, bool hasTimestamp)
    {
        using var cmd = conn.CreateCommand();
        var json = JsonSerializer.Serialize(entity, JsonOpts);
        if (hasTimestamp)
        {
            cmd.CommandText = $"INSERT INTO {table} (id, json_value, updated_at) VALUES ($id, $json, $ts) ON CONFLICT(id) DO UPDATE SET json_value = $json, updated_at = $ts;";
            cmd.Parameters.AddWithValue("$ts", DateTime.UtcNow.ToString("O"));
        }
        else
        {
            cmd.CommandText = $"INSERT INTO {table} (id, json_value) VALUES ($id, $json) ON CONFLICT(id) DO UPDATE SET json_value = $json;";
        }
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$json", json);
        cmd.ExecuteNonQuery();
    }

    // ISettingsService
    public Task<AppSettings> GetSettingsAsync(CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM kv_store WHERE key = 'app_settings';";
        var raw = cmd.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(raw))
        {
            var defaults = new AppSettings();
            return Task.FromResult(defaults);
        }

        var settings = JsonSerializer.Deserialize<AppSettings>(raw, JsonOpts) ?? new AppSettings();
        return Task.FromResult(settings);
    }

    public Task<AppSettings> SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var json = JsonSerializer.Serialize(settings, JsonOpts);
        cmd.CommandText = """
            INSERT INTO kv_store (key, json_value, updated_at)
            VALUES ('app_settings', $json, $ts)
            ON CONFLICT(key) DO UPDATE SET json_value = $json, updated_at = $ts;
            """;
        cmd.Parameters.AddWithValue("$json", json);
        cmd.Parameters.AddWithValue("$ts", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
        return Task.FromResult(settings);
    }

    public Task<List<LlmProviderConfig>> GetProvidersAsync(CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM llm_providers ORDER BY updated_at ASC;";
        using var reader = cmd.ExecuteReader();
        var list = new List<LlmProviderConfig>();
        while (reader.Read())
        {
            var item = JsonSerializer.Deserialize<LlmProviderConfig>(reader.GetString(0), JsonOpts);
            if (item is not null) list.Add(item);
        }
        return Task.FromResult(list);
    }

    public async Task<LlmProviderConfig?> GetProviderAsync(string providerId, CancellationToken ct = default)
    {
        var all = await GetProvidersAsync(ct);
        return all.FirstOrDefault(p => p.Id == providerId);
    }

    public async Task<LlmProviderConfig> SaveProviderAsync(LlmProviderConfig provider, string? rawApiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(provider.Id))
        {
            provider.Id = "prov-" + Guid.NewGuid().ToString("N")[..8];
        }

        var existing = await GetProviderAsync(provider.Id, ct);
        if (rawApiKey is not null)
        {
            provider.EncryptedApiKey = string.IsNullOrWhiteSpace(rawApiKey)
                ? string.Empty
                : _secretProtector.Protect(rawApiKey.Trim());
        }
        else if (existing is not null)
        {
            provider.EncryptedApiKey = existing.EncryptedApiKey;
        }

        foreach (var m in provider.Models)
        {
            m.ProviderId = provider.Id;
        }
        provider.UpdatedAtUtc = DateTime.UtcNow;

        using var conn = OpenConnection();
        UpsertRow(conn, "llm_providers", provider.Id, provider, hasTimestamp: true);
        return provider;
    }

    public Task DeleteProviderAsync(string providerId, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM llm_providers WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", providerId);
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    public async Task<string> GetDecryptedApiKeyAsync(string providerId, CancellationToken ct = default)
    {
        var prov = await GetProviderAsync(providerId, ct);
        if (prov is null || string.IsNullOrWhiteSpace(prov.EncryptedApiKey))
        {
            return string.Empty;
        }
        return _secretProtector.Unprotect(prov.EncryptedApiKey);
    }

    // Custom Modes persistence helpers for ModePolicyService
    public Task<List<ModeProfile>> LoadCustomModesAsync(CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM custom_modes;";
        using var reader = cmd.ExecuteReader();
        var list = new List<ModeProfile>();
        while (reader.Read())
        {
            var m = JsonSerializer.Deserialize<ModeProfile>(reader.GetString(0), JsonOpts);
            if (m is not null) list.Add(m);
        }
        return Task.FromResult(list);
    }

    public Task SaveCustomModeRowAsync(ModeProfile mode, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        UpsertRow(conn, "custom_modes", mode.Id, mode, hasTimestamp: false);
        return Task.CompletedTask;
    }

    public Task DeleteCustomModeRowAsync(string modeId, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM custom_modes WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", modeId);
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    // IChatRepository
    public Task<List<ChatSession>> GetSessionsAsync(string? workspacePath = null, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        if (!string.IsNullOrWhiteSpace(workspacePath))
        {
            cmd.CommandText = "SELECT id, workspace_path, title, active_mode_id, provider_id, model_id, created_at, updated_at FROM chat_sessions WHERE workspace_path = $ws OR workspace_path = '' ORDER BY updated_at DESC LIMIT 50;";
            cmd.Parameters.AddWithValue("$ws", workspacePath);
        }
        else
        {
            cmd.CommandText = "SELECT id, workspace_path, title, active_mode_id, provider_id, model_id, created_at, updated_at FROM chat_sessions ORDER BY updated_at DESC LIMIT 50;";
        }

        using var reader = cmd.ExecuteReader();
        var list = new List<ChatSession>();
        while (reader.Read())
        {
            list.Add(new ChatSession
            {
                Id = reader.GetString(0),
                WorkspacePath = reader.GetString(1),
                Title = reader.GetString(2),
                ActiveModeId = reader.GetString(3),
                ProviderId = reader.IsDBNull(4) ? null : reader.GetString(4),
                ModelId = reader.IsDBNull(5) ? null : reader.GetString(5),
                CreatedAtUtc = DateTime.Parse(reader.GetString(6)).ToUniversalTime(),
                UpdatedAtUtc = DateTime.Parse(reader.GetString(7)).ToUniversalTime()
            });
        }
        return Task.FromResult(list);
    }

    public Task<ChatSession?> GetSessionAsync(string sessionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return Task.FromResult<ChatSession?>(null);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, workspace_path, title, active_mode_id, provider_id, model_id, created_at, updated_at FROM chat_sessions WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", sessionId);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return Task.FromResult<ChatSession?>(null);

        var session = new ChatSession
        {
            Id = reader.GetString(0),
            WorkspacePath = reader.GetString(1),
            Title = reader.GetString(2),
            ActiveModeId = reader.GetString(3),
            ProviderId = reader.IsDBNull(4) ? null : reader.GetString(4),
            ModelId = reader.IsDBNull(5) ? null : reader.GetString(5),
            CreatedAtUtc = DateTime.Parse(reader.GetString(6)).ToUniversalTime(),
            UpdatedAtUtc = DateTime.Parse(reader.GetString(7)).ToUniversalTime()
        };
        reader.Close();

        using var msgCmd = conn.CreateCommand();
        msgCmd.CommandText = "SELECT json_value FROM chat_messages WHERE session_id = $sid ORDER BY created_at ASC;";
        msgCmd.Parameters.AddWithValue("$sid", sessionId);
        using var msgReader = msgCmd.ExecuteReader();
        while (msgReader.Read())
        {
            var m = JsonSerializer.Deserialize<ChatMessage>(msgReader.GetString(0), JsonOpts);
            if (m is not null) session.Messages.Add(m);
        }

        return Task.FromResult<ChatSession?>(session);
    }

    public Task<ChatSession> CreateOrUpdateSessionAsync(ChatSession session, CancellationToken ct = default)
    {
        session.UpdatedAtUtc = DateTime.UtcNow;
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO chat_sessions (id, workspace_path, title, active_mode_id, provider_id, model_id, created_at, updated_at)
            VALUES ($id, $ws, $title, $mode, $prov, $model, $created, $updated)
            ON CONFLICT(id) DO UPDATE SET
                workspace_path = $ws,
                title = $title,
                active_mode_id = $mode,
                provider_id = $prov,
                model_id = $model,
                updated_at = $updated;
            """;
        cmd.Parameters.AddWithValue("$id", session.Id);
        cmd.Parameters.AddWithValue("$ws", session.WorkspacePath ?? string.Empty);
        cmd.Parameters.AddWithValue("$title", session.Title);
        cmd.Parameters.AddWithValue("$mode", session.ActiveModeId);
        cmd.Parameters.AddWithValue("$prov", (object?)session.ProviderId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$model", (object?)session.ModelId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created", session.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$updated", session.UpdatedAtUtc.ToString("O"));
        cmd.ExecuteNonQuery();
        return Task.FromResult(session);
    }

    public Task AppendMessageAsync(ChatMessage message, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO chat_messages (id, session_id, json_value, created_at)
            VALUES ($id, $sid, $json, $created);
            UPDATE chat_sessions SET updated_at = $created WHERE id = $sid;
            """;
        cmd.Parameters.AddWithValue("$id", message.Id);
        cmd.Parameters.AddWithValue("$sid", message.SessionId);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(message, JsonOpts));
        cmd.Parameters.AddWithValue("$created", message.CreatedAtUtc.ToString("O"));
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    public Task DeleteSessionAsync(string sessionId, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            DELETE FROM chat_messages WHERE session_id = $id;
            DELETE FROM chat_sessions WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", sessionId);
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    // IAuditRepository
    public Task LogAsync(AuditLogEntry entry, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO audit_logs (id, timestamp_utc, json_value) VALUES ($id, $ts, $json);";
        cmd.Parameters.AddWithValue("$id", entry.Id);
        cmd.Parameters.AddWithValue("$ts", entry.TimestampUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(entry, JsonOpts));
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    public Task<List<AuditLogEntry>> GetRecentLogsAsync(int limit = 100, CancellationToken ct = default)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM audit_logs ORDER BY timestamp_utc DESC LIMIT $lim;";
        cmd.Parameters.AddWithValue("$lim", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<AuditLogEntry>();
        while (reader.Read())
        {
            var e = JsonSerializer.Deserialize<AuditLogEntry>(reader.GetString(0), JsonOpts);
            if (e is not null) list.Add(e);
        }
        return Task.FromResult(list);
    }

    // IRulesSkillsService
    public Task<List<CustomRule>> GetRulesAsync(CancellationToken ct = default)
        => ReadSimpleTableAsync<CustomRule>("rules");

    public Task<CustomRule> SaveRuleAsync(CustomRule rule, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rule.Id)) rule.Id = "rule-" + Guid.NewGuid().ToString("N")[..8];
        using var conn = OpenConnection();
        UpsertRow(conn, "rules", rule.Id, rule, hasTimestamp: false);
        return Task.FromResult(rule);
    }

    public Task DeleteRuleAsync(string id, CancellationToken ct = default)
        => DeleteSimpleRowAsync("rules", id);

    public async Task<List<AgentSkill>> GetSkillsAsync(string? workspaceRoot = null, CancellationToken ct = default)
    {
        var dbSkills = await ReadSimpleTableAsync<AgentSkill>("skills");
        if (!string.IsNullOrWhiteSpace(workspaceRoot) && Directory.Exists(workspaceRoot))
        {
            foreach (var skillsDir in new[]
            {
                Path.Combine(workspaceRoot, ".ai", "skills"),
                Path.Combine(workspaceRoot, ".escode", "skills")
            })
            {
                if (!Directory.Exists(skillsDir)) continue;
                foreach (var skillFile in Directory.EnumerateFiles(skillsDir, "SKILL.md", SearchOption.AllDirectories))
                {
                    var folderName = Path.GetFileName(Path.GetDirectoryName(skillFile)) ?? "custom";
                    if (dbSkills.All(s => !string.Equals(s.SlashCommand, folderName, StringComparison.OrdinalIgnoreCase)))
                    {
                        dbSkills.Add(new AgentSkill
                        {
                            Id = $"ws-skill-{folderName}",
                            SlashCommand = folderName,
                            Name = $"Workspace Skill: {folderName}",
                            Description = skillFile,
                            InstructionsMarkdown = await File.ReadAllTextAsync(skillFile, ct),
                            IsEnabled = true
                        });
                    }
                }
            }
        }
        return dbSkills;
    }

    public Task<AgentSkill> SaveSkillAsync(AgentSkill skill, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(skill.Id)) skill.Id = "skill-" + Guid.NewGuid().ToString("N")[..8];
        skill.SlashCommand = skill.SlashCommand.Trim().TrimStart('/');
        using var conn = OpenConnection();
        UpsertRow(conn, "skills", skill.Id, skill, hasTimestamp: false);
        return Task.FromResult(skill);
    }

    public Task DeleteSkillAsync(string id, CancellationToken ct = default)
        => DeleteSimpleRowAsync("skills", id);

    // IAgentJobRepository
    public List<AgentJob> LoadRecentJobs(int limit = 50)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_value FROM agent_jobs ORDER BY started_at DESC LIMIT $lim;";
        cmd.Parameters.AddWithValue("$lim", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<AgentJob>();
        while (reader.Read())
        {
            var job = JsonSerializer.Deserialize<AgentJob>(reader.GetString(0), JsonOpts);
            if (job is not null)
            {
                // Recover interrupted jobs across API restarts into Paused instead of stale Running
                if (job.Status is AgentTaskStatus.Running or AgentTaskStatus.Pending or AgentTaskStatus.WaitingForApproval)
                {
                    job.Status = AgentTaskStatus.Paused;
                    job.Logs.Add($"[{DateTime.UtcNow:HH:mm:ss}] Paused automatically after API restart.");
                }
                list.Add(job);
            }
        }
        return list;
    }

    public void UpsertJob(AgentJob job)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO agent_jobs (id, started_at, json_value)
            VALUES ($id, $started, $json)
            ON CONFLICT(id) DO UPDATE SET
                started_at = $started,
                json_value = $json;
            """;
        cmd.Parameters.AddWithValue("$id", job.Id);
        cmd.Parameters.AddWithValue("$started", job.StartedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(job, JsonOpts));
        cmd.ExecuteNonQuery();
    }

    public Task<List<McpServerConfig>> GetMcpServersAsync(CancellationToken ct = default)
        => ReadSimpleTableAsync<McpServerConfig>("mcp_servers");

    public Task<McpServerConfig> SaveMcpServerAsync(McpServerConfig server, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(server.Id)) server.Id = "mcp-" + Guid.NewGuid().ToString("N")[..8];
        using var conn = OpenConnection();
        UpsertRow(conn, "mcp_servers", server.Id, server, hasTimestamp: false);
        return Task.FromResult(server);
    }

    public Task DeleteMcpServerAsync(string id, CancellationToken ct = default)
        => DeleteSimpleRowAsync("mcp_servers", id);

    private Task<List<T>> ReadSimpleTableAsync<T>(string table)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT json_value FROM {table};";
        using var reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
        {
            var item = JsonSerializer.Deserialize<T>(reader.GetString(0), JsonOpts);
            if (item is not null) list.Add(item);
        }
        return Task.FromResult(list);
    }

    private Task DeleteSimpleRowAsync(string table, string id)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"DELETE FROM {table} WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }
}
