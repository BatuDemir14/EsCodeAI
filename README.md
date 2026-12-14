# EsCode AI IDE

EsCode, **SOLID / Clean Architecture (.NET 10 Backend)** ve **Electron + React + TypeScript + Monaco Editor** üzerine kurulu, yerel (LM Studio, Ollama, vLLM) ve bulut (OpenAI, Anthropic Claude, OpenRouter) LLM modelleriyle çalışan modern bir masaüstü kodlama IDE'sidir.

## Gereksinimler
- **Windows 10 / 11**, **macOS** veya **Linux**
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js 20+](https://nodejs.org/)
- *(İsteğe bağlı)* Yerel modeller için **LM Studio** (`http://127.0.0.1:1234/v1`) veya **Ollama**

## Hızlı Başlangıç — Windows (Tek Tık)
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

## Hızlı Başlangıç — macOS / Linux
Gereksinimler aynıdır: .NET 10 SDK, Node.js 20+ ve `curl`. .NET SDK'yı Microsoft'un `dotnet-install.sh` betiğiyle kullanıcı dizinine (`~/.dotnet`) kurduysanız PATH'e eklemeniz gerekmez; başlatıcı ve Electron bu konumu da arar.

```bash
git clone https://github.com/emresoyleriz/EsCodeAI.git
cd EsCodeAI
./start-escode.sh
```

`start-escode.sh` ilk çalıştırmada eksik olanları **otomatik** hazırlar ve ardından uygulamayı açar:
1. `dotnet build backend/EsCode.sln` ile backend'i derler.
2. `desktop/` içinde `npm install` ve `npm run build` çalıştırır.
3. Backend'i `dotnet EsCode.Api.dll` ile `http://127.0.0.1:5188` üzerinde başlatır, `/api/health` yanıt verince Electron penceresini açar.
4. Pencere kapanınca kendi başlattığı backend'i durdurur (zaten çalışan ve aynı `ESCODE_API_TOKEN` ile başlatılmış bir backend varsa onu kullanır ve dokunmaz).

Yerel API her açılışta üretilen bir oturum belirteciyle korunur: başlatma betikleri (`start-escode.sh`, `Start-EsCode.ps1`) rastgele bir değer üretir ve bunu yalnızca `ESCODE_API_TOKEN` ortam değişkeniyle backend'e ve Electron'a iletir. Belirteç olmadan gelen istekler `401` alır (`/api/health` hariç). Zaten çalışan bir backend farklı bir belirteçle başlatılmışsa betik durur; önce o süreci kapatın.

Backend günlüğü yalnızca sizin kullanıcınızın yazabildiği bir dizine yazılır: macOS'ta `~/Library/Logs/EsCode/api.log`, Linux'ta `${XDG_STATE_HOME:-~/.local/state}/escode/api.log`.

Farklı bir adres kullanmak için: `ESCODE_API_URL=http://127.0.0.1:5200 ./start-escode.sh`

Platform farkları:
- Entegre terminal ve agent'ın `run_terminal` aracı komutları Windows'ta PowerShell, macOS/Linux'ta `/bin/sh` ile çalıştırır; arayüz buna göre "PowerShell" veya "Terminal" olarak etiketlenir.
- Kısayol ipuçları macOS'ta `Cmd`, Windows/Linux'ta `Ctrl` olarak gösterilir.

## Kurulabilir paketler ve güncelleme

`desktop/` içinde `npm run pack` (klasör) veya `npm run dist` (kurulum dosyaları) .NET gerektirmeyen paketler
üretir; `v*` etiketi `.github/workflows/release.yml` ile üç platform için taslak sürüm oluşturur. İmzalama için
gereken gizli değişkenler (`MAC_CSC_LINK`, `MAC_CSC_KEY_PASSWORD`, `APPLE_API_KEY_P8`, `APPLE_API_KEY_ID`,
`APPLE_API_ISSUER`, `WIN_CSC_LINK`, `WIN_CSC_KEY_PASSWORD`, `WIN_PUBLISHER_NAME`) ve güncelleme akışı:
[docs/PAKETLEME_VE_GUNCELLEME.md](docs/PAKETLEME_VE_GUNCELLEME.md). Sertifika yoksa paketler imzasızdır ve
kendini güncellemez.

## Mimari
- `backend/EsCode.Domain` — Çekirdek varlıklar, enum'lar ve modeller
- `backend/EsCode.Application` — `AgentOrchestrator`, `ToolLoopGuard`, `PlanExecutionService`, `ModelCapabilityService`, `TerminalApprovalService`, `MultiAgentManager`
- `backend/EsCode.Infrastructure` — SQLite + DPAPI şifreli gizli anahtar deposu, OpenAI/Anthropic istemcileri, `DefaultDenyToolBroker`, `WorkspaceCodeVerifier`, `ProcessTerminalService`, `GitCliService` (worktree destekli)
- `backend/EsCode.Api` — REST + SSE Streaming API
- `backend/EsCode.Tests` — xUnit mimari, entegrasyon ve P0 coding-agent eval testleri
- `desktop/` — Electron + React 19 + Monaco Editor + Canlı Çoklu Terminal + VS Code Explorer + macOS/Apple HIG Chat UI

## Testleri Çalıştırma
Backend (Windows, macOS ve Linux'ta aynı komut):
```bash
cd backend
dotnet test EsCode.sln --nologo --filter "FullyQualifiedName!~LiveLmStudio"
```

Masaüstü arayüzü:
```bash
cd desktop
npm install
npm run lint
npm run format:check
npm test
npm run build
```

## CI
`.github/workflows/ci.yml` her pull request'te ve `main`'e yapılan her push'ta çalışır:
- **Backend:** `ubuntu-latest`, `windows-latest` ve `macos-latest` üzerinde derleme (uyarılar hata sayılır) ve `dotnet test`; biçim denetimi (`dotnet format --verify-no-changes`) Ubuntu'da.
- **Desktop:** `npm ci`, `npm run lint`, `npm run format:check`, `npm run build`, `npm test`.
