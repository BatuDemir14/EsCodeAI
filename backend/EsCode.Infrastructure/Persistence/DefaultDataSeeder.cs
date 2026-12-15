using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace EsCode.Infrastructure.Persistence;

/// <summary>Inserts the built-in providers, skills and defaults into an empty database.</summary>
public sealed class DefaultDataSeeder
{
    private readonly SqliteConnectionFactory _db;

    public DefaultDataSeeder(SqliteConnectionFactory db)
    {
        _db = db;
    }

    public void SeedIfEmpty()
    {
        using var conn = _db.OpenConnection();
        SeedDefaultsIfEmpty(conn);
    }

    private static void SeedDefaultsIfEmpty(SqliteConnection conn)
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
                SqliteJson.UpsertRow(conn, "llm_providers", p.Id, p, hasTimestamp: true);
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
            SqliteJson.UpsertRow(conn, "rules", defaultRule.Id, defaultRule, hasTimestamp: false);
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
                SqliteJson.UpsertRow(conn, "skills", s.Id, s, hasTimestamp: false);
            }
        }
    }
}
