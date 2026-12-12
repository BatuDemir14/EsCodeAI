# EsCode AI IDE – SOLID & Clean Architecture Specification

## 1. Architectural Overview

EsCode is designed as a multi-project, strictly separated **Clean Architecture (SOLID)** system consisting of a **5-project .NET 10 Backend Solution** and an independent **Electron + React 19 + Monaco Editor Desktop Client**.

```
EsCode/
├── backend/
│   ├── EsCode.sln
│   ├── EsCode.Domain/           # Core Entities, Enums, Value Objects (0 external dependencies)
│   ├── EsCode.Application/      # SOLID Use-Case Interfaces, Mode Policies, Agent Orchestrator
│   ├── EsCode.Infrastructure/   # SQLite, DPAPI Encryption, OpenAI/Anthropic/LM Studio Clients,
│   │                            # Default-Deny Tool Broker, Git CLI, Diff Review, Terminal
│   ├── EsCode.Api/              # ASP.NET Core .NET 10 REST + SSE Streaming Host (127.0.0.1:5188)
│   └── EsCode.Tests/            # xUnit Unit, Security, Persistence & Live LLM Integration Tests
└── desktop/                     # Electron + React 19 + TypeScript + Vite + Monaco Editor IDE
```

## 2. SOLID Principles Applied

- **Single Responsibility Principle (SRP)**:
  - `ModePolicyService` owns mode permissions and system directives (`Agent`, `Plan`, `Debug`, `Multitask`, `Ask`, and `Custom` modes).
  - `DefaultDenyToolBroker` exclusively validates tool permissions, workspace path boundaries, settings gates, and audit logging.
  - `DiffReviewService` manages checkpoints, SHA-256 stale-content verification, unified diffs, Accept, and Reject rollbacks.
  - `DpapiSecretProtector` handles encryption/decryption of API keys at rest.
- **Open/Closed Principle (OCP)**:
  - Every agent tool implements `IToolHandler`. Adding a new tool (e.g., MCP tool, Browser tool, Linter tool) requires zero changes to `AgentOrchestrator` or `DefaultDenyToolBroker`.
  - Every LLM provider implements `ILlmClient` via `ILlmClientFactory` (`OpenAiCompatibleLlmClient` for LM Studio/Ollama/OpenAI/OpenRouter/vLLM, `AnthropicLlmClient` for Claude).
- **Liskov Substitution Principle (LSP)**:
  - Local models (e.g., `google/gemma-4-12b-qat` on LM Studio `http://127.0.0.1:1234`) and cloud models (OpenAI, Claude) conform to the identical streaming `ILlmClient` contract, including reasoning traces (`reasoning_content`) and tool calls.
- **Interface Segregation Principle (ISP)**:
  - Fine-grained interfaces (`IWorkspaceService`, `IContextEngine`, `IGitService`, `ITerminalService`, `IDiffReviewService`, `ISettingsService`, `IRulesSkillsService`, `IMultiAgentManager`) prevent fat dependencies.
- **Dependency Inversion Principle (DIP)**:
  - Controllers (`EsCode.Api`) and Orchestrators (`EsCode.Application`) depend strictly on abstractions, never concrete SQLite, Process, or HTTP implementations.
