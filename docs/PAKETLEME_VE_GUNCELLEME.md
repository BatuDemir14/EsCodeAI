# Paketleme, imzalama hazırlığı ve otomatik güncelleme (S19)

Bu belge kurulabilir paketlerin nasıl üretildiğini, imzalama için hangi gizli değişkenlerin gerektiğini ve
otomatik güncellemenin nasıl çalıştığını anlatır.

## Paketler

| Platform | Çıktı                    | Mimari       |
| -------- | ------------------------ | ------------ |
| macOS    | `.dmg` + `.zip`          | arm64 ve x64 |
| Windows  | NSIS kurulum (`.exe`)    | x64          |
| Linux    | `.AppImage` + `.deb`     | x64          |

Araç: `electron-builder` 26.18.0 (MIT). Yapılandırma: `desktop/scripts/builderConfig.cjs`
(`desktop/electron-builder.config.cjs` yalnızca onu yükler).

### Yerelde paket üretmek

```bash
cd desktop
npm ci
npm run build                                   # arayüz (CSP eklenir)
node scripts/publish-backend.mjs                # bu makinenin platformu için backend
# macOS hedefleri arm64 ve x64'tür; ikisi için de backend gerekir:
#   node scripts/publish-backend.mjs --rid osx-arm64 && node scripts/publish-backend.mjs --rid osx-x64
# Backend'i eksik bir mimari paketlenirse derleme durur (scripts/afterPack.cjs).
npx electron-builder --config electron-builder.config.cjs --dir --publish never   # yalnızca klasör
npx electron-builder --config electron-builder.config.cjs --publish never         # kurulum dosyaları
```

`npm run pack` / `npm run dist` aynı adımları sırayla çalıştırır. Çıktılar `desktop/release/` altındadır
(git'e eklenmez).

### Ne paketlenir

- **Backend:** `dotnet publish` ile kendi kendine yeten (self-contained), tek dosyalı `EsCode.Api` (Windows'ta
  `EsCode.Api.exe`), hedef makinede .NET gerekmez. Yanında yerel kütüphaneler durur: `e_sqlite3` (SQLite) ve
  kod dizini için beş tree-sitter dilbilgisi (`backend/Directory.Build.targets`). Paketin içinde
  `Resources/backend/` (macOS) veya `resources/backend/` (Windows/Linux) altındadır.
- **Sürüm:** tek kaynak `desktop/package.json` `version` alanıdır; backend `-p:Version=` ile aynı sürümle
  derlenir ve `/api/health` bunu `version` olarak bildirir. `v*` etiketi bu sürümle aynı olmalıdır.
- **node-pty:** yerel eklenti `app.asar` dışına açılır (`asarUnpack`); macOS'taki `spawn-helper` paketleme
  sırasında çalıştırılabilir yapılır (`scripts/afterPack.cjs`).
- **Arayüz:** `dist/` (Vite çıktısı). Arayüz bağımlılıkları (React, Monaco, xterm…) Vite paketine gömülüdür;
  `node_modules` içinde yalnızca `electron-updater` ve `node-pty` taşınır.

### Paketli uygulamanın açılışı

1. Uygulama 5188 boşsa onu, doluysa boş bir loopback portunu seçer.
2. Paketteki backend'i bu porta, **her başlatma denemesi için yeni** bir oturum belirteciyle başlatır
   (`ESCODE_API_TOKEN`, yalnız ortam değişkeniyle), `ESCODE_PACKAGED_APP=1` (yalnızca `file://` sayfasına izin
   veren CORS; Vite geliştirme kökenleri kapalı) ve `ESCODE_PARENT_PID` (uygulama çökerse backend kendini kapatır).
3. Sağlık denetimi belirteci **göndermez**: rastgele bir `challenge` gönderir, backend
   `HMAC-SHA256(SHA-256(belirteç), "challenge:port")` ile yanıtlar. Yanıt doğrulanmadan belirteç ne o porta ne
   de arayüze verilir. Böylece porta yerleşmiş yabancı bir program belirteci göremez.
4. Backend başlatılamazsa hata penceresi gösterilir; ayrıntılar `<kullanıcı günlük klasörü>/backend.log`
   dosyasındadır.
5. Uygulamadan çıkınca (macOS'ta Cmd+Q; pencereyi kapatmak uygulamayı kapatmaz) terminaller ve backend
   kapatılır: önce SIGTERM (backend dil sunucularını ve MCP sunucularını kapatır), 5 sn sonra SIGKILL; Windows'ta
   `taskkill /T /F` ile tüm süreç ağacı.

### Veri konumu

Veritabanı, kod dizinleri ve anahtar dosyası paketli sürümde de kullanıcı veri klasöründe kalır
(macOS `~/Library/Application Support/EsCode`, Windows `%LOCALAPPDATA%\EsCode`, Linux `~/.local/share/EsCode`);
güncelleme bunlara dokunmaz. Electron'un kendi profili (tercihler, önbellek, günlükler) ayrı bir klasördedir
(`EsCode AI IDE`). `ESCODE_DATA_DIR=/mutlak/yol` verilirse backend verisi oraya, Electron profili
`<ESCODE_DATA_DIR>/desktop` altına taşınır ve macOS Anahtar Zinciri kullanılmaz (testler ve taşınabilir kurulum).

## Güvenlik sertleştirmesi (paketli sürüm)

- Pencere: `contextIsolation`, `sandbox`, `nodeIntegration: false`, `webviewTag: false`, yeni pencere açma ve
  uygulama sayfasından başka yere gitme engelli; yalnızca panoya yazma izni verilir.
- **CSP** (`desktop/csp.mjs`, yalnızca üretim derlemesine eklenir):
  `default-src 'none'; script-src 'self'; worker-src 'self'; style-src 'self' 'unsafe-inline';
  img-src 'self' data: blob:; font-src 'self' data:; connect-src http://127.0.0.1:* http://localhost:*;
  object-src 'none'; frame-src 'none'; form-action 'none'; base-uri 'none'`.
  `'unsafe-inline'` yalnızca stiller içindir (Monaco ve xterm çalışma anında `<style>` ekler).
- **Electron fuse'ları:** RunAsNode kapalı, NODE_OPTIONS kapalı, `--inspect` kapalı,
  EmbeddedAsarIntegrityValidation açık, OnlyLoadAppFromAsar açık, LoadBrowserProcessSpecificV8Snapshot kapalı,
  CookieEncryption kapalı (çerez kullanılmıyor; macOS Anahtar Zinciri istemini önler),
  GrantFileProtocolExtraPrivileges açık (sayfa ve Monaco worker'ları `file://` üzerinden yüklenir).

## İmzalama — gerekli gizli değişkenler (GitHub Secrets)

Hiçbir sertifika, parola veya anahtar depoya konmaz. Gizli değişkenler yoksa derleme **imzasız** olur ve sürüm
notunda belirtilir.

| Gizli değişken          | Ne                                                                          |
| ----------------------- | --------------------------------------------------------------------------- |
| `MAC_CSC_LINK`          | "Developer ID Application" sertifikası (.p12), base64                       |
| `MAC_CSC_KEY_PASSWORD`  | .p12 parolası                                                               |
| `APPLE_API_KEY_P8`      | Noter onayı için App Store Connect API anahtarı (.p8 dosyasının içeriği)    |
| `APPLE_API_KEY_ID`      | Bu anahtarın kimliği                                                        |
| `APPLE_API_ISSUER`      | Issuer ID                                                                   |
| `WIN_CSC_LINK`          | Authenticode sertifikası (.pfx), base64                                     |
| `WIN_CSC_KEY_PASSWORD`  | .pfx parolası                                                               |
| `WIN_PUBLISHER_NAME`    | Sertifikadaki yayıncı adı (CN); güncellemelerin imza denetimi için zorunlu  |

- macOS: sertifika varsa hardened runtime ile imzalanır (yalnızca `allow-jit` ve
  `allow-unsigned-executable-memory` istisnaları, `desktop/buildResources/entitlements.mac.plist`); API anahtarı da
  varsa noter onayı yapılır. Sertifika yoksa uygulama yalnızca ad-hoc imzalanır (Apple Silicon'da çalışması için).
- Windows: `WIN_CSC_LINK` ve `WIN_PUBLISHER_NAME` birlikte varsa yayıncı adı `app-update.yml` dosyasına yazılır.

## Otomatik güncelleme

`electron-updater` 6.8.11 (MIT), kaynak sabittir: `github.com/emresoyleriz/EsCodeAI` Releases (HTTPS). Kaynak
koddaki bir sabittir; backend, sayfa veya ayarlar değiştiremez. Taslak ve ön sürümler sunulmaz, eski sürüme
dönülmez (`allowDowngrade = false`).

Akış:

1. Açılışta (izin verilen durumlarda) yeni sürüm **denetlenir**, indirilmez.
2. Sağ altta "Yeni sürüm mevcut — **İndir**" çıkar; indirme yalnızca tıklamayla başlar (birinci onay).
3. İndirme bitince "**Yeniden başlat ve güncelle**"; tıklayınca ana süreç bir kez daha sorar (ikinci onay).
   Ajan yanıt üretirken veya arka planda bitmemiş ajan görevi varken yeniden başlatma reddedilir.
4. Ayarlar → Genel → "Otomatik güncellemeler" ile tamamen kapatılabilir.

Ne doğrulanır:

| Platform | Koşul                                                  | Doğrulama                                                                 |
| -------- | ------------------------------------------------------ | ------------------------------------------------------------------------- |
| macOS    | Uygulama Developer ID ile imzalı olmalı                | Squirrel.Mac güncellemenin aynı kimlikle imzalı olduğunu denetler; SHA-512 |
| Windows  | `publisherName` tanımlı ve çalışan uygulama imzalı     | Kurulum dosyasının Authenticode imzası ve yayıncı adı; SHA-512            |
| Linux    | —                                                      | İmza denetimi yok → kendini güncellemez; sürümler sayfasından elle kurulur |

İmzasız macOS/Windows derlemeleri ve Linux güncelleme denetlemez; ayarlarda nedeni yazar. Geliştirme
(`electron .`), testler ve `ESCODE_DISABLE_UPDATES=1` ortamında hiç denetim yapılmaz.

## Yayın iş akışı

`.github/workflows/release.yml`: `v*` etiketi itildiğinde (veya elle, `draft_release` seçilerek) üç platform için
paket üretir, iş akışı çıktısı olarak yükler ve **taslak** GitHub sürümü oluşturur (SHA256SUMS ile). Taslağı
bir sorumlu inceleyip yayımlar; güncelleyici ancak o zaman görür. Eylemler commit SHA'sı ile sabitlenmiştir;
derleme işleri yalnızca `contents: read`, taslak işi `contents: write` izni alır.

Her PR'da CI, Linux için `electron-builder --dir` derlemesi ve duman testi (`scripts/smoke-packaged.mjs`)
çalıştırır: paketli uygulamayı geçici bir veri klasörüyle başlatır, `/api/health` 200 ve belirteç kanıtını
bekler, CSP ihlali olmadığını denetler, uygulamayı kapatır ve backend süreci kalmadığını doğrular.

## Derleme sırasında indirilenler

- `npm ci`: `electron` paketi Electron ikilisini GitHub'dan indirir (SHA-256 doğrulamalı, `@electron/get`).
- `electron-builder`: hedef platformun Electron zip'i (aynı doğrulama) ve kendi yardımcı araçları
  (GitHub'daki `electron-builder-binaries` sürümlerinden: simge paketi, NSIS, AppImage araçları). Yerel macOS
  derlemesinde `icons-bundle.tar.gz` indirildiği görüldü.
- `dotnet publish`: NuGet paketleri ve hedef RID için .NET çalışma zamanı paketi (nuget.org).

Kurulumda (son kullanıcı) hiçbir şey indirilmez.
