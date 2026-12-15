# EsCode AI IDE

EsCode, **SOLID / Clean Architecture (.NET 10 Backend)** ve **Electron + React + TypeScript + Monaco Editor** üzerine kurulu, yerel (LM Studio, Ollama, vLLM) ve bulut (OpenAI, Anthropic Claude, OpenRouter) LLM modelleriyle çalışan modern bir masaüstü kodlama IDE'sidir.

## Gereksinimler
- **Windows 10 (1809 veya sonrası) / 11**, **macOS** veya **Linux**
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (yalnızca runtime yetmez; `dotnet --list-sdks` 10.x göstermeli)
- [Node.js 20+](https://nodejs.org/) (npm ile birlikte gelir; CI Node 22 kullanır)
- Windows'ta ek bir şey gerekmez: başlatıcı Windows'un yerleşik **Windows PowerShell 5.1**'i ile çalışır
  (PowerShell 7 de olur). Etkileşimli terminal (`node-pty`) Windows için hazır derlenmiş gelir; Visual Studio /
  C++ derleme araçları gerekmez.
- *(İsteğe bağlı)* Yerel modeller için **LM Studio** (`http://127.0.0.1:1234/v1`) veya **Ollama**

## Hızlı Başlangıç — Windows (Tek Tık)
Depoyu klonladıktan sonra tek yapmanız gereken **`Start-EsCode.bat`** dosyasına çift tıklamaktır:

```powershell
git clone https://github.com/emresoyleriz/EsCodeAI.git
cd EsCodeAI
.\Start-EsCode.bat
```

`Start-EsCode.bat`, `Start-EsCode.ps1`'i `powershell -ExecutionPolicy Bypass` ile çalıştırır; yürütme ilkesini
değiştirmeniz gerekmez. Betik sırasıyla şunları **otomatik** yapar:
1. İlk çalıştırmada ve backend kaynakları değiştiğinde (ör. `git pull` sonrası) `dotnet build backend/EsCode.sln`
   ile .NET 10 backend'i derler (ilk derleme NuGet paketlerini indirir, birkaç dakika sürebilir).
2. `desktop/node_modules` yoksa veya `package-lock.json` değiştiyse `npm install`, arayüz kaynakları değiştiyse
   `npm run build` çalıştırır.
3. Her açılışta yeni bir oturum belirteci üretir, `EsCode.Api`'yi gizli bir pencerede `http://127.0.0.1:5188`
   üzerinde başlatır, backend'in belirteci bildiğini HMAC kanıtıyla doğrular ve Electron IDE penceresini açar.
4. Pencere kapanınca kendi başlattığı backend'i (ve onun başlattığı süreçleri) durdurur; konsol penceresi
   kapatılırsa backend kendini durdurur. Eski bir başlatıcının sahipsiz bıraktığı `EsCode.Api.exe` bulunursa
   (aynı klasörden, başlatanı kapanmış) önce o durdurulur.

Veriler (veritabanı, ayarlar, şifreli anahtarlar) `%LOCALAPPDATA%\EsCode` altındadır; `ESCODE_DATA_DIR` ile
başka bir klasöre taşınabilir.

Kurulumu pencere açmadan denetlemek için (ör. yeni bir makinede):

```powershell
.\Start-EsCode.bat -SmokeTest
```

Bu kip backend'i gerekirse derler, yeni bir belirteç ve geçici bir veri klasörüyle başlatır, belirteç kanıtını
doğrular, API'yi dener (ayarlar, Türkçe karakterli bir klasörü açma, UTF-8 dosya, dosya ağacı, sohbet oturumu,
bir terminal komutu), backend'i durdurup geride süreç kalmadığını denetler. `[Smoke] OK` görürseniz hazırsınız.
Gerçek veri klasörünüze dokunmaz.

Sorun giderme (Windows):
- *"The backend on http://127.0.0.1:5188 ... different session token"*: başka bir EsCode penceresi açık. Onu
  kapatın ya da Görev Yöneticisi'nde `EsCode.Api.exe`'yi sonlandırın.
- *Backend build failed* ve "dosya kullanımda" hatası: açık bir EsCode penceresi derlenmiş backend'i kilitliyor;
  pencereyi kapatıp yeniden başlatın.
- Arayüz eski görünüyorsa `desktop\dist` klasörünü silip yeniden başlatın.

## Hızlı Başlangıç — macOS / Linux
Gereksinimler aynıdır: .NET 10 SDK, Node.js 20+ ve `curl`. .NET SDK'yı Microsoft'un `dotnet-install.sh` betiğiyle kullanıcı dizinine (`~/.dotnet`) kurduysanız PATH'e eklemeniz gerekmez; başlatıcı ve Electron bu konumu da arar.

```bash
git clone https://github.com/emresoyleriz/EsCodeAI.git
cd EsCodeAI
./start-escode.sh
```

`start-escode.sh` ilk çalıştırmada (ve kaynaklar değiştiğinde) gerekenleri **otomatik** hazırlar ve ardından
uygulamayı açar:
1. `dotnet build backend/EsCode.sln` ile backend'i derler.
2. `desktop/` içinde `npm install` ve `npm run build` çalıştırır.
3. Backend'i `dotnet EsCode.Api.dll` ile `http://127.0.0.1:5188` üzerinde başlatır, `/api/health` yanıt verince Electron penceresini açar.
4. Pencere kapanınca kendi başlattığı backend'i durdurur (zaten çalışan ve aynı `ESCODE_API_TOKEN` ile başlatılmış bir backend varsa onu kullanır ve dokunmaz).

Yerel API her açılışta üretilen bir oturum belirteciyle korunur: başlatma betikleri (`start-escode.sh`, `Start-EsCode.ps1`) rastgele bir değer üretir ve bunu yalnızca `ESCODE_API_TOKEN` ortam değişkeniyle backend'e ve Electron'a iletir. Belirteç olmadan gelen istekler `401` alır (`/api/health` hariç). Zaten çalışan bir backend farklı bir belirteçle başlatılmışsa betik durur; önce o süreci kapatın.

Backend günlüğü yalnızca sizin kullanıcınızın yazabildiği bir dizine yazılır: macOS'ta `~/Library/Logs/EsCode/api.log`, Linux'ta `${XDG_STATE_HOME:-~/.local/state}/escode/api.log`.

Farklı bir adres kullanmak için: `ESCODE_API_URL=http://127.0.0.1:5200 ./start-escode.sh`

Pencere açmadan denetim: `./start-escode.sh --smoke-test` (Windows'taki `-SmokeTest` ile aynı adımlar).

Platform farkları:
- Entegre terminal ve agent'ın `run_terminal` aracı komutları Windows'ta PowerShell, macOS/Linux'ta `/bin/sh` ile çalıştırır; arayüz buna göre "PowerShell" veya "Terminal" olarak etiketlenir. Windows'ta komut çıktısı konsol kod sayfasından (Türkçe Windows'ta 857) bağımsız olarak UTF-8 okunur.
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
- **Desktop:** `ubuntu-latest` ve `windows-latest` üzerinde `npm ci`, `npm run lint`, `npm run build`, `npm test` (`ESCODE_REQUIRE_PTY=1`: `node-pty` yüklenmezse hata; Windows'ta gerçek PowerShell ile PTY testleri); `npm run format:check` Ubuntu'da.
- **Başlatıcı duman testi:** Windows'ta `Start-EsCode.bat -SmokeTest` (Windows PowerShell 5.1) ve PowerShell 7 ile `Start-EsCode.ps1 -SmokeTest`; Linux ve macOS'ta `start-escode.sh --smoke-test`. Depo, boşluk ve Türkçe karakter içeren bir klasöre çekilir.
- **Paket duman testi:** Linux'ta `electron-builder --dir`; Windows'ta imzasız NSIS kurulum dosyası, açılmış uygulama ve sessiz kurulumla (Türkçe karakterli klasöre) kurulan uygulama başlatılır: `/api/health`, belirteç kanıtı, sayfanın belirteci alması, CSP, terminal oturumu (`--check-pty`), 5188 doluyken başka port, kapanınca geride süreç kalmaması; ardından kaldırılır.
