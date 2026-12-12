# EsCode AI IDE

Cursor, Claude Code ve Antigravity deneyimini yerel (LM Studio, Ollama, vLLM) ve ücretli bulut LLM modelleriyle (OpenAI, Anthropic Claude, OpenRouter vb.) birleştiren, **SOLID / Clean Architecture** prensipleriyle ayrı katmanlarda inşa edilmiş masaüstü AI IDE uygulaması.

## Mimari Yapı (Ayrı Projeler - SOLID)

### 1. Backend (`backend/EsCode.sln` - .NET 10)
- **`EsCode.Domain`**: Saf domain varlıkları, mod izin bayrakları (`ToolPermissionFlags`), enum ve değer nesneleri.
- **`EsCode.Application`**: SOLID servis arayüzleri (`ILlmClient`, `IToolHandler`, `IToolBroker`, `IModePolicyService`, `IDiffReviewService`, `IGitService`, `IContextEngine`, `IAgentOrchestrator`) ve çoklu-ajan orkestrasyonu.
- **`EsCode.Infrastructure`**:
  - **SQLite (`SqliteStorageContext`)**: WAL modunda oturumlar, mesajlar, ayarlar, kurallar, skill'ler, bekleyen diff checkpoint'leri ve denetim kayıtları (`%LOCALAPPDATA%\EsCode\escode_state.db`).
  - **Windows DPAPI Şifreleme (`DpapiSecretProtector`)**: API anahtarları hiçbir zaman düz metin (plaintext) saklanmaz.
  - **LLM İstemcileri**: `OpenAiCompatibleLlmClient` (LM Studio `http://127.0.0.1:1234/v1` `google/gemma-4-12b-qat`, Ollama, OpenAI, OpenRouter — canlı `reasoning_content` düşünme akışı + native `tool_calls` + XML fallback) ve `AnthropicLlmClient` (Claude `/v1/messages`).
  - **Default-Deny Tool Broker (`DefaultDenyToolBroker`)**: Modlara ve ayarlara göre araç izinlerini gerçek zamanlı denetler ve `audit_logs` tablosuna kaydeder.
  - **Diff & Checkpoint Sistemi (`DiffReviewService`)**: SHA-256 tabanlı stale-content koruması, satır bazlı unified diff ve tek tıkla **Accept / Reject (Rollback)**.
  - **Git & Terminal (`GitCliService`, `ProcessTerminalService`)**: Gerçek branch, stage/unstage, AI commit mesajı üretimi, commit, push/pull, diff ve PowerShell terminal çalıştırma.
- **`EsCode.Api`**: `http://127.0.0.1:5188` üzerinde çalışan bağımsız REST + Server-Sent Events (`text/event-stream`) API sunucusu.
- **`EsCode.Tests`**: xUnit birim, güvenlik, Diff geri alma ve canlı LM Studio entegrasyon testleri.

### 2. Masaüstü İstemcisi (`desktop/` - Electron + React 19 + TypeScript + Monaco Editor)
- Sol Activity Bar & Kenar Çubuğu: **Explorer**, **Codebase Search**, **Source Control (Git)**, **Rules & Skills (`SKILL.md`)**, **Multi-Agent Manager**.
- Orta Panel: Çok sekmeli **Monaco Editor**, **`Ctrl+K` AI Inline Edit**, yan yana **Monaco DiffEditor** (Accept / Reject / Accept All / Reject All), alt panelde **Entegre Terminal**, **Pending Review** ve **Tool Broker Audit**.
- Sağ Panel: **Streaming AI Agent Chat**, katlanabilir **Model Reasoning (Thinking)** kartı, canlı araç çağrı kartları, `@Git` / `@file` bağlam etiketleri, `/solid-api` slash skill'leri, **Mod Seçici** (`Agent`, `Plan`, `Debug`, `Multitask`, `Ask`, + Özel Modlar) ve **Model Seçici**.
- **Model Studio & Settings**: Yerel veya ücretli sağlayıcı ekleme, `/v1/models` üzerinden canlı model keşfi, bağlantı testi, DPAPI şifreli API key yönetimi.

## Çalıştırma

### Tek Tıkla Masaüstü Uygulamasını Başlatma
`Start-EsCode.bat` dosyasına çift tıklayın veya PowerShell'den çalıştırın:
```powershell
.\Start-EsCode.ps1
```

### Manuel Geliştirici Modu
```powershell
# 1. Backend API
cd backend
dotnet run --project EsCode.Api --urls http://127.0.0.1:5188

# 2. Electron + Vite Hot-Reload Desktop
cd ../desktop
npm run electron:dev
```
