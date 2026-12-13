# EsCode AI IDE

EsCode, **SOLID / Clean Architecture (.NET 10 Backend)** ve **Electron + React + TypeScript + Monaco Editor** üzerine kurulu, yerel (LM Studio, Ollama, vLLM) ve bulut (OpenAI, Anthropic Claude, OpenRouter) LLM modelleriyle çalışan modern bir masaüstü kodlama IDE'sidir.

## Gereksinimler
- **Windows 10 / 11**
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js 20+](https://nodejs.org/)
- *(İsteğe bağlı)* Yerel modeller için **LM Studio** (`http://127.0.0.1:1234/v1`) veya **Ollama**

## Hızlı Başlangıç (Tek Tık)
Depoyu klonladıktan sonra tek yapmanız gereken **`Start-EsCode.bat`** dosyasına çift tıklamaktır:

```powershell
git clone https://github.com/emresoyleriz/EsCodeAI.git
cd EsCodeAI
.\Start-EsCode.bat
```

İlk çalıştırmada `Start-EsCode.ps1` eksikse sırasıyla şunları **otomatik** yapar:
1. `dotnet build backend/EsCode.sln` ile .NET 10 backend'i derler.
2. `desktop/` içinde `npm install` ve `npm run build` ile masaüstü arayüzünü hazırlar.
3. `EsCode.Api` sunucusunu `http://127.0.0.1:5188` üzerinde başlatıp Electron IDE penceresini açar.

## Mimari
- `backend/EsCode.Domain` — Çekirdek varlıklar, enum'lar ve modeller
- `backend/EsCode.Application` — `AgentOrchestrator`, `ToolLoopGuard`, `PlanExecutionService`, `ModelCapabilityService`, `AiWorkspaceService`, `TerminalApprovalService`, `MultiAgentManager`
- `backend/EsCode.Infrastructure` — SQLite + DPAPI şifreli gizli anahtar deposu, OpenAI/Anthropic istemcileri, `DefaultDenyToolBroker`, `WorkspaceCodeVerifier`, `ProcessTerminalService`, `GitCliService` (worktree destekli)
- `backend/EsCode.Api` — REST + SSE Streaming API
- `backend/EsCode.Tests` — xUnit mimari, entegrasyon ve P0 coding-agent eval testleri
- `desktop/` — Electron + React 19 + Monaco Editor + Canlı Çoklu Terminal + VS Code Explorer + macOS/Apple HIG Chat UI

## Testleri Çalıştırma
```powershell
cd backend
dotnet test EsCode.sln --nologo --filter "FullyQualifiedName!~LiveLmStudio"
```
