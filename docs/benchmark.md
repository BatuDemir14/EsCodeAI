# Ajan benchmark'ı

`backend/EsCode.Benchmarks`, EsCode ajanını küçük ve kendi kendini doğrulayan görevlerde ölçen bir konsol
projesidir. Görevler gerçek ajan döngüsünden (`IAgentOrchestrator`) geçer; API sunucusu başlatılmaz, port
açılmaz. Her görev kendi geçici veri dizininde ve kendi geçici çalışma alanında koşar.

## Ne ölçer

Görev başına ve toplamda:

- başarı (gizli doğrulama geçti mi) ve başarısızlık kategorisi,
- tur sayısı, model gidiş-dönüş sayısı, araç çağrıları (araç bazında), başarısız araç çağrıları,
- komut onayı istekleri ve reddedilenler,
- prompt / completion / önbellek (okuma, yazma) token'ları,
- tahmini maliyet (yalnızca modelin fiyatı biliniyorsa; bilinmiyorsa `—`, hiçbir şey tahmin edilmez),
- süre, doğrulama süresi, değişen dosyalar,
- döngü koruması ya da sınır (cap) nedeniyle duruşlar.

Başarısızlık kategorileri: `verification_failed`, `cap_hit`, `loop_guard`, `model_error`, `approval_needed`,
`skipped`, `other`. Ajanın neden durduğu akış olaylarından genel olarak okunur; tanınmayan bir neden `other` olur.

İki mod vardır:

| Mod | Ne yapar | Ne zaman |
|---|---|---|
| `scripted` | Hazır model senaryolarını gerçek ajan döngüsünden geçirir. Sağlayıcı, anahtar ve ağ yoktur. **Koşucuyu doğrular (izolasyon, sınırlar, onay politikası, gizli doğrulama, raporlama); model kalitesini ÖLÇMEZ.** | CI'da ve her değişiklikte |
| `live` | Görevleri sizin sağlayıcınız ve modelinizle koşar. Token harcar. | Yalnızca siz, bilerek |

## Görev seti

`backend/EsCode.Benchmarks/Suite/` altında altı özgün görev vardır:

| Görev | Dil | Ne istenir | Gizli doğrulama neyi denetler |
|---|---|---|---|
| `cli-calculator` | Python | `calc.py` komut satırı hesap makinesi | işlem önceliği, tekli eksi, çıktı biçimi, birleşik argümanlar, sıfıra bölme ve geçersiz ifadede çıkış kodu 2, `eval`/`exec` kullanılmaması |
| `todo-module` | Node.js | `todo.js` yapılacaklar modülü | ekleme, tamamlama, silme, süzme, istatistik, serileştirme, kopya döndürme |
| `tictactoe-logic` | Python | XOX oyun mantığı | hamle kuralları, kazanan/berabere tespiti, geçersiz hamleler |
| `falling-blocks` | Node.js | Düşen bloklu ızgara oyunu mantığı (şekilleri çağıran verir) | hareket, çarpışma, yerleşme, satır temizleme, puan, oyun sonu |
| `bugfix-inventory` | Python | Hatalı bir stok modülünü düzeltme (başlangıç dosyası var) | hataların giderildiği ve davranışın bozulmadığı |
| `refactor-report` | Node.js | Bir rapor modülünü yeniden düzenleme (görünür testler var) | görünür testlerin değişmediği ve geçtiği, yeni fonksiyonların dışa aktarıldığı |

Araç zinciri (node, python) makinede yoksa görev `skipped: toolchain missing` olarak kaydedilir; koşu bozulmaz.

## Scripted mod (CI)

```bash
dotnet run --project backend/EsCode.Benchmarks -- --mode scripted
```

- `benchmark-results/results.json` ve `benchmark-results/report.md` yazılır (`--out <dizin>` ile değişir;
  `benchmark-results/` git tarafından yok sayılır).
- Her görevin bir `solve` senaryosu vardır; ayrıca kasıtlı olarak başarısız olan senaryolar bulunur: yanlış çözüm
  (`verification_failed`), hiç bitmeyen yazma (`cap_hit`), aynı çağrıyı yineleme (`loop_guard`) ve yasak komut
  (`approval_needed`). Rapordaki "failed" satırları bu yüzden beklenen sonuçlardır; `Expected` sütunu `(met)` der.
- Bir senaryonun beklentisi tutmazsa çıkış kodu 1 olur. Kullanım hatası ya da reddedilen koşu: 2.
- CI'da hem `EsCode.Tests` içindeki uçtan uca test hem de ayrı bir "Agent benchmark (scripted)" adımı koşar; rapor
  iş özetine eklenir. Tüm koşu birkaç saniye sürer.

## Live mod (adım adım)

Live modu yalnızca siz çalıştırırsınız; CI çalıştırmaz.

1. **Riski kabul edin.** Model, çalışma alanına kod yazar ve bu kod makinenizde **korumasız (sandbox'sız), sizin
   kullanıcı haklarınızla** çalıştırılır: ağa erişebilir, sizin okuyup yazabildiğiniz her dosyaya erişebilir.
   Koşucu yalnızca ortam değişkenlerini temizler ve çalışma dizinini geçici bir klasöre alır; bu bir sandbox
   değildir. Kabul edilemezse bir konteyner, sanal makine ya da ayrı bir kullanıcı hesabı kullanın.
2. **Anahtarı ortama koyun** (dosyaya ya da komut satırına değil):
   ```bash
   export MY_PROVIDER_KEY=...        # değişkenin adı sizin seçiminiz
   ```
3. **Sağlayıcıyı tanımlayın.** Ya ortam değişkenleriyle:
   ```bash
   export ESCODE_BENCH_PROVIDER=openai            # openai (OpenAI uyumlu her uç nokta) | anthropic
   export ESCODE_BENCH_BASE_URL=https://api.openai.com/v1
   export ESCODE_BENCH_MODEL=<model kimliği>
   export ESCODE_BENCH_API_KEY_ENV=MY_PROVIDER_KEY   # anahtarın ADI, kendisi değil
   export ESCODE_BENCH_INPUT_PRICE_PER_MTOK=2        # isteğe bağlı, milyon token başına USD
   export ESCODE_BENCH_OUTPUT_PRICE_PER_MTOK=10      # isteğe bağlı
   ```
   ya da bir dosyayla (`--config provider.json`):
   ```json
   {
     "providerType": "openai",
     "baseUrl": "http://127.0.0.1:1234/v1",
     "modelId": "<model kimliği>",
     "apiKeyEnv": "MY_PROVIDER_KEY",
     "inputPricePerMTok": 2,
     "outputPricePerMTok": 10
   }
   ```
   Dosyada `apiKey` gibi bilinmeyen bir alan varsa koşu reddedilir. Yerel bir uç nokta (127.0.0.1, localhost)
   için `apiKeyEnv` gerekmez.
4. **Tavanı görün.** Onaysız çalıştırın; hiçbir şey koşmaz, görev sayısı ile token/maliyet tavanı yazdırılır:
   ```bash
   dotnet run --project backend/EsCode.Benchmarks -- --mode live
   ```
5. **Onaylayın ve koşun:**
   ```bash
   dotnet run --project backend/EsCode.Benchmarks -- --mode live --allow-agent-code --yes
   ```
   `--allow-agent-code` olmadan live mod başlamaz. `--yes` olmadan da başlamaz.
6. **Öncekiyle karşılaştırın:**
   ```bash
   dotnet run --project backend/EsCode.Benchmarks -- --mode live --allow-agent-code --yes \
     --out benchmark-results/yeni --compare benchmark-results/eski/results.json
   ```

Diğer seçenekler: `--task <id>` (yinelenebilir), `--lang en|tr` (prompt dili), `--keep-workspaces` (her görevin
son çalışma alanını `<out>/workspaces` altına kopyalar), `--tasks-dir <dizin>`, `--list`, `--help`.

## Sınırlar ve güvenlik

**İzolasyon.** Koşucu `escode-bench-<rastgele>` adında bir geçici kök dizin oluşturur; her görev bunun altında
kendi `data/` (veritabanı), `ws/` (çalışma alanı) ve `scratch/` dizinini alır. Şu durumlarda koşu **reddedilir**:
veri dizini varsayılan kullanıcı konumuysa (`~/Library/Application Support/EsCode`, `%APPDATA%\EsCode`,
`~/.config/EsCode`) ya da kökün dışındaysa; çalışma alanı kökün altında değilse; kök, sistemin geçici dizini
altında değilse. Kullanıcının gerçek veritabanı hiç açılmaz. Koşu bitince geçici dizinler silinir; kalıcı çıktı
yalnızca `--out` altındadır. Silme ve kopyalama sembolik bağlantıları izlemez.

**Gizli doğrulama.** Doğrulama dosyaları görev klasörünün `verify/` dizinindedir ve ajanın turu bitmeden çalışma
alanına hiç kopyalanmaz; prompt bunlardan söz etmez. Tur bittikten sonra `__verify__/` altına kopyalanır ve
araç zinciri argüman dizisiyle (kabuk yok), zaman aşımıyla ve temizlenmiş ortamla çalıştırılır. Testler, koşu
boyunca çalışma alanında ve modele giden isteklerde bu dosyaların izinin bulunmadığını denetler.

**Onay politikası.** Uygulamanın komut güvenliği analizi ve onay kapısı açık kalır (terminal politikası "ask",
boş izin listesi). Onay sorusunu kullanıcı yerine benchmark politikası yanıtlar; toptan bir atlama yoktur:

- *Onaylanır:* tek ve yalın bir komut (boru, yönlendirme, değişken, `;`, `&` yok); programı görevin araç zinciri
  (`node` ya da `python`/`python3`); seçenekleri kısa listeden (`node --check`, `node --test`; `python -B`, `-u`,
  `-m unittest`, `-m py_compile`); diğer argümanları çalışma alanına göreli adlar.
- *Ajanın yazdığı kodu çalıştıran* komutlar (`node x.js`, `python x.py`, `-m unittest`, `--test`) satır içi kod
  gibi değerlendirilir: yalnızca `--allow-agent-code` verildiyse onaylanır. Verilmediyse reddedilir, görev
  `approval_needed` olur ve gizli doğrulama da (ajanın dosyalarını içe aktardığı için) çalıştırılmaz. Sözdizimi
  denetimleri (`node --check`, `python -m py_compile`) kod çalıştırmaz ve bu izne gerek duymaz.
  Scripted modda izin açıktır, çünkü yalnızca depodaki hazır dosyalar çalışır.
- *Reddedilir ve "approval needed" sayılır:* geri kalan her şey (paket kurulumu, ağ araçları, kabuklar, mutlak
  yollar, `..`, `-e`/`-c` ile satır içi kod).

Onaylanan komut, politikanın denetlediği argüman dizisiyle kabuksuz başlatılır; ortamı temizlenir (anahtar ve
token içeren değişkenler geçmez, `HOME` ve geçici dizin sandbox'a bakar), zaman aşımı vardır ve süre dolunca
süreç ağacı öldürülür. Onaylanmayan komut hiç başlatılmaz.

**Sağlanmayan şey: kapsama (containment).** Argüman denetimleri yalnızca hangi komut satırının başlatılacağına
karar verir. Çalışan kod sıradan bir kullanıcı sürecidir: ağı kullanabilir ve çalışma alanı dışındaki dosyalara
erişebilir. Taşınabilir ve ucuz bir işletim sistemi sandbox'ı (macOS, Linux ve Windows'ta aynı biçimde çalışan)
eklenmemiştir. `web_fetch` aracı benchmark'ta kayıtlı değildir, ama bu ağ erişimini engellemez.

**Sınırlar (caps).** Görev başına: duvar saati süresi, tur, model gidiş-dönüşü, araç çağrısı ve token
(`task.json` içindeki `limits`; varsayılanlar 300 sn, 1, 25, 40, 250000). Sınıra ulaşmak bir çökme değil,
kaydedilen bir sonuçtur (`cap_hit` ve hangi sınır).

**Anahtar.** Anahtar yalnızca çalışma anında ortamdan okunur ve yalnızca sağlayıcı isteğine gider. Rapora,
günlüğe, çıktılara, komut satırına ya da geçici veritabanına yazılmaz; yakalanan hata metinlerinden
`[REDACTED]` ile silinir. Süreç başlarken anahtar görünümlü ortam değişkenleri süreçten kaldırılır, böylece
alt süreçlere geçmez.

**Rapor metni.** Notlar, hata metinleri, dosya adları ve model kimlikleri güvenilmeyen girdidir. Önce gizli
bilgiler ve makineye özgü yollar temizlenir (`<workspace>`, `<sandbox>`, `<home>`), sonra Markdown'a kaçışlanır:
serbest metin, içindeki en uzun ters tırnak dizisinden uzun bir çitle kod bloğuna alınır; tablo hücreleri ve liste
ögelerinde `<`, `>`, `[`, `]`, `!`, `|` ve satır sonları etkisizleştirilir.

## Raporu okumak

- **Başlık:** tarih (UTC), koşucu commit'i, model, prompt dili, platform ve araç zinciri sürümleri, şema sürümü.
  Kullanıcı adı, ev dizini ya da makine adı yer almaz.
- **Summary:** toplamlar. `Est. cost` yalnızca fiyat biliniyorsa doludur.
- **Tasks:** görev başına bir satır. `Result` = `passed` / `failed` / `skipped`; `Category` başarısızlık
  kategorisi; `Stop reason` ajanın neden durduğu; `Denied` reddedilen komut sayısı. Scripted modda `Expected`
  sütunu senaryonun beklenen sonucunu ve tutup tutmadığını gösterir.
- **Notes:** araç çağrıları, onaylar, değişen dosyalar ve varsa doğrulama çıktısının sonu.
- **Comparison** (`--compare` ile): görev başına önceki/şimdiki sonuç, `regressed` / `fixed` / `new` / `removed`
  ve gidiş-dönüş, araç çağrısı, token, maliyet, süre farkları. Model ya da mod farklıysa uyarı yazılır.

`results.json` aynı verinin kararlı, sürümlü (`schemaVersion: 1`) biçimidir; görev anahtarı `id` ya da
`id#senaryo`dur.

Model davranışı deterministik olmadığı için tek bir live koşu bir örneklemdir; karşılaştırırken aynı modeli,
aynı prompt dilini ve aynı görev setini kullanın.

## Yeni görev eklemek

1. `backend/EsCode.Benchmarks/Suite/<id>/` klasörünü açın. `id`: küçük harf, rakam ve `-` (2–49 karakter);
   klasör adıyla aynı olmalıdır.
2. `task.json` yazın: `id`, `title`, `toolchain` (`node` | `python`), `prompt.en` ve `prompt.tr`, isteğe bağlı
   `followUps`, `limits`, ve `verify` (`args`: `__verify__/<dosya>` ile biten argümanlar; `timeoutSeconds`).
   Prompt, doğrulama dosyalarının adını ya da varlığını söylememelidir.
3. Gerekirse `starter/` altına başlangıç dosyalarını koyun (çalışma alanına aynen kopyalanır).
4. `verify/` altına gizli doğrulamayı yazın: yalnızca standart kitaplık, başarıda çıkış kodu 0. Giriş dosyasına
   `ESCODE-BENCH-HIDDEN-VERIFY` yorumunu ekleyin; sızıntı testleri bu işareti arar.
5. `scripted/solve.json` (beklenti `success`) ve dosyalarını `scripted/files/` altına ekleyin. İsterseniz
   başarısız, döngüye giren ya da yasak komut isteyen senaryolar ekleyin; senaryo `name` alanı da görev kimliği
   kuralına uyar. Adımlarda `$file`, `{{n}}`, `{{python}}`, `{{node}}` ve `repeatForever` kullanılabilir.
6. Görev özgün olmalıdır: var olan bir oyunun ya da ürünün adını, parça adlarını, görsellerini, seviye ya da
   puan tablolarını kopyalamayın.
7. `dotnet run --project backend/EsCode.Benchmarks -- --mode scripted --task <id>` ile deneyin ve
   `dotnet test backend/EsCode.sln --filter "FullyQualifiedName~Benchmarks"` çalıştırın (görev sayısı 5–7
   aralığında tutulur).
