# AI Kodlama Ajanları Araştırması ve EsCode Geliştirme Yol Haritası

**Araştırma tarihi:** 13 Aralık 2026  
**Amaç:** Antigravity, Cursor, Claude Code ve Cline'ın kamuya açık mimari/ürün davranışlarından ders çıkarıp EsCode için ölçülebilir, aşamalı bir kalite planı oluşturmak.  
**Kapsam:** Bu belge kod değişikliği değildir. EsCode kaynak kodu statik olarak incelenmiş, rakiplerin birinci taraf belgeleri ve Cline'ın açık kaynak deposu araştırılmıştır. Bu araştırma sırasında test veya uygulama çalıştırılmamıştır.

> Rakiplerin ürün içi sistem istemleri, model eğitimleri, yönlendiricileri ve servis altyapılarının tamamı açık değildir. Aşağıda “Belgelenmiş” denilenler yayımlanmış kaynaklara dayanır; kapalı alanlara ilişkin çıkarımlar kesin bilgi olarak sunulmaz.

## Yönetici özeti

İyi bir kodlama ajanının kalitesi yalnızca kullandığı modelden gelmez. Modelin önüne doğru repo bağlamını getiren, ona güvenilir araçlar sağlayan, işin durumunu kaydeden, izinleri uygulayan ve sonucu gerçek build/test/diagnostics ile doğrulayan **agent harness** belirleyicidir.

EsCode'un başlangıç noktası iyi: katmanlı .NET/React mimarisi, OpenAI-uyumlu ve Anthropic istemcileri, izinleri araç çalışırken de denetleyen `DefaultDenyToolBroker`, yerel kod araması, diff/checkpoint, terminal onayı, kod doğrulama, `.md` planı ve araç döngüsü koruması var. Bu nedenle sıfırdan yeniden yazmak gerekmiyor.

Bu belgenin ikinci statik incelemesinde bazı maddelerin kısmen eklendiği görüldü; güncel ve öncelikli kalanlar Bölüm 9'da işaretlendi. Öncelik sırası şu an:

1. Plan görevlerinin ve doğrulamanın kanıtlanmadan **Complete** yapılmasını engellemek.
2. `.ai` repo indeksi oluşturulurken Plan/Ask gibi salt okunur işlerin çalışma alanını değiştirmesini engellemek.
3. Workspace sınırını symlink/junction kaçışlarına karşı ve terminali işletim sistemi düzeyinde güvenli hale getirmek.
4. İş devamı ve terminal onayını process/SSE ömründen bağımsız kalıcı hale getirmek; web-fetch SSRF sınırlarını tamamlamak.
5. Eval altyapısını gerçek model/sağlayıcı koşularıyla anlamlı kalite ölçümüne dönüştürmek.
6. Model uyumu, sağlayıcı hata dayanıklılığı ve repo retrieval'ını ilerletmek; ardından browser/MCP/worktree/multi-agent yatırımlarını ölçerek seçmek.

Önerilen sıra: **önce doğruluk ve izin sınırları, sonra kalıcı yürütme ve ölçüm, ardından model/bağlam kalitesi, son olarak browser, MCP ve paralel çalışma.** Her aşama için geçiş ölçütleri sağlanmadan sonraki faza atlanmamalı.

## 1. Rakiplerde belgelenen yaklaşım

| Ürün | Kamuya açık kaynaklardan doğrulanabilen yaklaşım | EsCode için çıkarım |
|---|---|---|
| **Cursor** | Cursor, agent harness'ını sistem yönergeleri/kurallar, araçlar ve modelin bileşimi olarak tanımlıyor; desteklediği modellere göre yönerge ve araçları iç eval'lerle ayarladığını söylüyor. Agent; dosya düzenleme, repo arama, terminal ve web araçlarını kullanıyor. Kod tabanında tam metin arama yanında semantik arama kullanılıyor. Cursor'ın kendi testinde semantik aramanın doğruluğu ortalama %12,5 artırdığını bildirmesi şirketin kendi değerlendirmesidir; EsCode için garanti veya bağımsız sonuç değildir. Büyük işlerde Explore alt ajanı kendi bağlamında arama yapıp özet döndürebiliyor. | Aynı araç listesini her modele değişmeden vermek yerine model uyarlaması ve test matrisi gerekir. Ana konuşmayı arama çıktısıyla doldurmak yerine bağlam keşfini ayrı, özet döndüren bir aşamada tutmak faydalı. |
| **Claude Code** | Anthropic resmi belgeleri döngüyü **bağlamı topla → işlem yap → doğrula** olarak anlatıyor. Dosya/arama/terminal/web/code-intelligence araçları; proje talimatı ve bellek; beceriler, hooks, MCP ve bağlamı ayrılmış alt ajanlar bulunuyor. Alt ajanlar kendi araç çağrılarını ana konuşmadan ayırıp sonuç özeti döndürüyor. İç uygulamanın tüm kodu açık değil. | Ajanı yalnızca bir chat/completion döngüsü olarak değil, bağlam, eylem, doğrulama ve kalıcı talimatları yöneten bir çalışma zamanı olarak tasarlamak gerekir. Her bilgi türü her turda prompt'a doldurulmamalı. |
| **Google Antigravity** | Google'ın ürün belgelerinde agent-first arayüz, Agent Manager, workspace'ler, terminal, web browser/PDF ve canlı uygulama önizlemesi; Git Review; izin/çalıştırma modları; rules, skills, MCP ve yaşam döngüsüne bağlı JSON hooks bulunuyor. Agent Manager ile birden çok iş/ajan yönetilebiliyor. İç ajan ve model altyapısı kamuya açık kaynak kodu değil. | Browser/test/preview ile agent döngüsü arasında bağ kurmak, işi ve review'u sohbetten ayrı birinci sınıf nesneler yapmak ve kritik eylemleri hook/policy ile denetlemek gerekir. |
| **Cline** | Cline'ın [açık kaynak deposu](https://github.com/cline/cline) VS Code/JetBrains/CLI yüzeyleri olan bir ürün. README'de Plan ve Act modları, sağlayıcı çeşitliliği, `.clinerules`, skills, MCP, terminal çıktısını izleme, diff/checkpoint ve onay/auto-approve akışları anlatılıyor. Plan/Act rehberi mod değişiminde konuşma bağlamının taşındığını; ayrı modellerin plan ve uygulama için yapılandırılabildiğini belirtiyor. Yeni `ClineCore` araç rehberinde `read_files`, `search_codebase`, `run_commands`, `fetch_web_content`, `apply_patch`/`editor`, `skills`, `ask_question`, `submit_and_exit` gibi araçlar görülüyor. Repo mimarisi zamanla değiştiğinden bu araç adları tüm eski Cline dağıtımlarına genellenmemeli. | Açık kaynak kodu ürün iddialarını doğrulamaya yardım ediyor: modelin araç çağrısı, host'un izni, araç yürütmesi, sonuç mesajı ve tekrar model çağrısı açık bir döngü. EsCode'un avantajı Clean Architecture ve backend izin sınırı; geliştirilecek kısım bağlam, model uyumu, süreç dayanıklılığı ve değerlendirme. |

### Ortak desen

Bu araçlar için kamuya açık bilgilerden çıkan ortak yapı:

```text
Kullanıcı görevi
  → repo/konuşma/talimat bağlamını bul
  → modele göre ayarlanmış araçlarla adım seç
  → host izinleri denetleyip araçları çalıştırır
  → araç sonuçları modele geri beslenir
  → test/diagnostic/review ile sonucu doğrula
  → tamamla, kullanıcıdan bilgi/onay iste veya kalıcı şekilde duraklat
```

Model “araçları kullanabilir” demek, kaliteli araç kullanacağı anlamına gelmez. Cline ve LM Studio belgeleri de sağlayıcı/model/tool-use kalitesinin değiştiğini gösteriyor. Bu yüzden en değerli kıyas, pazarlama özelliklerini kopyalamak değil, EsCode'un bu döngüyü seçilen modelle ne kadar tutarlı tamamladığını ölçmektir.

## 2. EsCode'un mevcut durumu

### Güçlü ve mevcut parçalar

- **Katmanlar:** `EsCode.Domain`, `Application`, `Infrastructure`, `Api`, `Tests`; Electron, React, TypeScript ve Monaco masaüstü istemcisi.
- **Model bağlantıları:** `ILlmClient` arayüzü; OpenAI uyumlu endpoint'ler ve Anthropic streaming istemcisi. Bu, yerel LM Studio/Ollama ile bulut sağlayıcılarını aynı orchestration yüzeyine bağlar.
- **Araç altyapısı:** `IToolHandler`, `IToolBroker`, izin bayrakları, çalışma anında tekrar izin kontrolü ve audit log. Dosya listeleme/okuma/arama/yazma/toplu yazma/düzenleme, terminal ve Git araçları mevcut.
- **Repo bağlamı:** workspace ve `.gitignore` farkındalıklı dosya gezintisi, bellek içi kısa ömürlü lexical dosya indeksi, `@file` / `@Git`, açık dosya ve seçilmiş kod bağlamı.
- **Düzenleme ve geri alma:** diff/checkpoint, hash ile stale-content kontrolü, Accept/Reject akışı.
- **İş yürütme:** SSE streaming, plan dosyasını `plans/*.md` olarak saklama ve seçilen dosyayı Agent'a verme, çok turlu tool loop, çıktı sınırı, tekrarlanan iş koruması.
- **İzin/doğrulama:** terminal onayı akışı; JSON/HTML ve bazı kod yapısı kontrolleri; proje manifest kontrolü; teknolojiye göre build/test komutu çalıştırma ve sınırlı otomatik düzeltme döngüsü.
- **Test altyapısı:** xUnit test projesi mevcut. Bu araştırma sırasında testler çalıştırılmadı.

### Kalite açısından gözlenen boşluklar / riskler

1. **Bağlam araması hibrit değil:** `WorkspaceService` kısa süreli bir satır/anahtar kelime indeksi tutuyor. `ContextEngine` otomatik seçimde prompt içinden az sayıda kelime alıp eşleşme arıyor. Sembol çözümleme, çağrı grafiği, import/bağımlılık gezinme veya embedding tabanlı semantik retrieval görünmüyor. İlgili olmayan dosyaları modele vermeden çok dosyalı bir isteğin gerçek etki alanını bulmak zorlaşabilir.
2. **Model uyarlaması sınırlı:** istemciler sağlayıcı protokolüne göre ayrılmış olsa da tool-use davranışını her modelin kabiliyetine göre şekillendiren model profili/eval routing katmanı görünmüyor. Native tool calling ve XML fallback var; ancak kötü biçimli argüman, tool desteklemeyen model veya yanlış tool seçimi için model bazlı kalite kanıtı yok.
3. **Orchestrator büyük ve çok sorumluluklu:** `AgentOrchestrator.cs` içinde oturum, bağlam, plan, model çağrısı, tool loop, doğrulama, devam/sonlandırma ve durum güncelleme bir arada. Yaklaşık iki bin satırlık bu sınıf değişikliklerin regresyon riskini artırır; bağımsız test edilebilen küçük uygulama servislerine ayrılmalı.
4. **İş ve onay durumları kalıcı değil:** `ChatSession`/mesajlar SQLite'a yazılırken `MultiAgentManager` işleri ve `TerminalApprovalService` bekleyen onayları process belleğinde tutuyor. API kapanırsa veya SSE bağlantısı koparsa iş/onay durumunun güvenilir biçimde devam etmesi garanti değil. Kalıcı task checkpoint/resume gereksinimi değerlendirilmelidir.
5. **Bütçe sınırı gerekli, fakat kullanıcıya iyi yansıtılmalı:** ayar ve döngü koruması var; maksimum iterasyon/tekrar koruması sonsuz çalışmayı engelliyor. Gerçek ajanlar da kaynak ve güvenlik nedeniyle sınırsız değildir. Hedef “hiçbir koşulda durmasın” değil; duraklama nedenini, tamamlanan adımları ve devam yöntemini kaydeden, güvenli biçimde devam ettirilebilen iş akışıdır.
6. **Doğrulama dili net olmalı:** statik kontrol, build/test başarısı ve onay gerektiği için çalıştırılamayan kontrol ayrı sonuçlardır. Plan/iş “tamamlandı” demeden önce tüm zorunlu kabul kriterleri doğrulanmalı; kontrol çalışmadıysa başarı gibi gösterilmemelidir.
7. **Araç kapsamı IDE kalitesi için eksik:** LSP/derleyici tanıları, web araştırması, uygulama browser'ında etkileşimli doğrulama, iş bazlı Git worktree izolasyonu görünmüyor. Bunlar tek-ajan döngüsü güvenilir olduktan sonra eklenmeli.
8. **Çalışma ağacı kirli:** bu inceleme başlarken çok sayıda backend/desktop dosyası değiştirilmiş ve yeni servisler eklenmişti. Bu dosyaların sahipliği veya tamamlanma durumu varsayılmamalı; aşağıdaki plan mevcut durumun üzerine kurulur ve hiçbir değişikliği geri almayı önermez.

## 3. Önerilen geliştirme listesi

Efor yaklaşık ve göreli verilmiştir; her faz için önce kabul ölçütleri ve testler tanımlanmalıdır.

### P0 — Kalite ölçümü ve mevcut iş akışını sağlamlaştırma

**P0.1 — Coding-agent değerlendirme seti oluştur (M, ilk iş)**

- EsCode'un hedeflediği görevleri temsil eden, her biri küçük bir fixture repo, kullanıcı isteği, beklenen dosya/behavior ve çalıştırılabilir doğrulama komutu olan sabit görevler hazırla.
- Görev türleri: tek dosyalı bug fix, çok dosyalı API+UI özelliği, var olan kod mimarisine uyma, test hatasını düzeltme, plan dosyasını build etme, düşük bağlamlı/yanlış araç çağrısı, uzun terminal çıktısı, kullanıcı onayı gereken komut, iptal/yeniden başlatma.
- Aynı görevleri LM Studio'daki mevcut model ve seçili en az bir güçlü tool-calling bulut modeliyle tekrarla. Her tekrarın tohum/sürüm/ayarlarını kaydet.
- Metrikler: doğru repo bağlamı, doğru dosyalar, tool-call geçerliliği, kabul kriteri ve test geçişi, yanlış tamamlandı oranı, insan düzeltme miktarı, süre, tool/LLM çağrısı, token ve duraklama nedeni.
- **Kabul:** kalite iddiası her sürümde aynı fixture setinden raporlanıyor; test edilemeyenler ayrı görünüyor. Bir modelin tek başarılı demosu regresyon koruması sayılmıyor.

**P0.2 — Uzun iş ve onay için kalıcı run durumu (L)**

- `AgentJob` / agent run için SQLite'a kalıcı durum ve olay/özet checkpoint'i ekle: Running, WaitingForApproval, Paused, Completed, Failed, Cancelled; son tamamlanan tool ve plan adımı; model/sağlayıcı, workspace, session, resume bilgisi.
- İstek idempotency'si, kullanıcı iptali, SSE tekrar bağlanma ve API yeniden başlatması davranışlarını tasarla. Araç çalışması tekrarlanırsa aynı dosyayı/terminal komutunu ikinci kez çalıştırma tehlikesini ele al.
- Terminal onayı beklerken açıklama ve seçenekleri kalıcılaştır; app açılışında bekleyen onayı tekrar göster veya güvenli biçimde iptal edip nedenini bildir.
- İterasyon/token/zaman limiti kalsın; sınırda görev özeti, biten-kalan maddeler ve bir tıkla devam sağlansın. Sessizce “tamamlandı”ya dönmesin.
- **Kabul:** onay beklerken ve araç turu sınırında duraklatılan test işleri app/API restart sonrası doğru durum ve checkpoint ile devam ediyor; destructive tool tekrar edilmiyor; doğrulanmamış iş Complete görünmüyor.

**P0.3 — Orchestration sorumluluklarını ayır (L, artımlı)**

- `AgentOrchestrator`'u tek büyük refactor'da değiştirme. Önce characterization/integration testlerini ekle, sonra şu sınırları sırayla çıkar: `AgentRunCoordinator`, `ContextAssembler`, `ToolLoop`, `PlanExecutionService`, `VerificationPipeline`, `RunStateRepository`.
- LLM streaming ve API SSE sözleşmesini koru; her çıkarma adımını ayrı değişiklik olarak incele.
- **Kabul:** her servis kendi birim testiyle doğrulanabiliyor; mevcut chat/plan/tool/diff akışının entegrasyon testleri geçiyor.

### P1 — Model ve kod tabanı bağlamının kalitesini artırma

**P1.1 — Model yetenek kaydı ve model-özel tool adapter (L)**

- Model profilinde native tools, JSON/schema uyumu, streaming, context/output limiti, vision gibi doğrulanmış yetenekleri sakla. Sağlayıcının bildirdiği capability ile küçük bir canlı probe sonucunu ayır.
- Native tool çağrısını öncele; tool argümanlarını JSON schema ile doğrula. Geçersiz çağrıda sınırlı, açıklayıcı repair denemesi yap; bilinmeyen/izin verilmeyen aracı asla yürütme. Serbest biçimli XML'i yalnızca geriye dönük adapter olarak sınırla.
- Plan ve uygulamada ayrı model seçimini destekle; ancak plan içeriğini dosya/JSON plan objesiyle uygulama modeline açıkça aktar. Yalnızca devasa eski sohbet geçmişine güvenme.
- Her sağlayıcı/model kombinasyonunu P0 eval setinde ölç; “tool destekliyor” checkbox'ı başarı kanıtı olmasın.
- **Kabul:** native tools destekli LM Studio modeli, düşük kaliteli/formatı bozuk tool çağrısı ve tools kapalı model için deterministik testler; hiçbir hatalı tool argümanı yürütülmüyor ve kullanıcıya anlaşılır geri bildirim veriliyor.

**P1.2 — Hibrit repo retrieval ve bağlam sıralama (L)**

- Hızlı exact/regex arama ve dosya adına dayalı retrieval'ı koru; yanına dil sunucusu/AST tabanlı sembol, import, çağrı ve referans araması ekle.
- Sonraki aşamada opt-in yerel embedding indeksi ekle. Önce dosya filtreleme (`.gitignore`, escode ignore, büyük/binary/secret dosyalar), incremental güncelleme, indeks yaşı ve kullanıcıya re-index kontrolü.
- Retrieval sıralaması: exact sembol/import/reference > ilgili test ve çağıranlar > lexical hits > semantic hits. Adayı modele vermeden önce dosya puanını ve token bütçesini kullan; gerekirse bir “explore” alt görevi yalnızca kaynak yolları + gerekçe özeti döndürsün.
- Context trace kaydet/göster: hangi dosya neden seçildi, kaç token aldı, hangi referanslar okunmadı. Gizli dosya içeriği loglama.
- **Kabul:** P0 geniş repo görevlerinde doğru ilgili dosya/testlerin bulunma oranı baseline'a kıyasla artıyor; alakasız dosya ve prompt token'ı azalmıyor; gizli/ignore dosyaları indekslenmiyor.

**P1.3 — Agent araçlarını iş akışına göre tasarla (M)**

- Temel araçlar: directory/file glob, exact/regex search, dosya okuma aralığı, patch/diff uygulama, batch patch, test/build seçme, tanı okuma, Git diff.
- Tool output'larını yapılandırılmış ve kısa tut: exit code, cwd, süre, stdout/stderr ayrı; dosya listeleri ve test sonuçları sınırlı sayıda; büyük çıktıda sayfalama/arama.
- Bağımsız salt-okunur işlemleri paralelleştir; aynı dosyaya yazma ve terminal mutasyonlarını seri yap. Her paralel tool için sınır koy.
- Tool-call UI durumlarını “araştırıyor / düzenliyor / test ediyor / onay bekliyor / durakladı” olarak olay türleriyle göster; tamamlanmış ve bekleyen işler ayırt edilsin.
- **Kabul:** büyük log/arama sonucu context limitini tüketmeden işleniyor; tool fail/deny sonuçları kaybolmuyor; paralel erişim yarış koşulu oluşturmuyor.

**P1.4 — Doğrulama/test seçimini değişen projeye uyarla (L)**

- Değişen dosyadan en yakın `.sln`/`.csproj`, `package.json`, test projesi ve ilgili testleri bul. “Önce en hedefli test”, sonra uygun proje build'i, riskli/geniş değişiklikte daha geniş test sırası uygula.
- Compiler/LSP diagnostics'i (C#, TypeScript vb.) dosya editinden sonra modele geri ver; static brace kontrolünü tek doğrulama olarak kullanma.
- Verify sonucunu `Passed`, `Failed`, `NotRun`, `NeedsApproval`, `TimedOut` gibi ayrıştır; reason/checker/komut/exit code kaydet. Erişim veya paket kurulum izni yoksa bunu açıkla.
- Başarısız testleri en fazla sınırlı onarım döngüsünde modele ver; aynı hatayı tekrar üretince loop guard devreye girsin.
- **Kabul:** build geçti/test çalışmadı durumu başarısız test gibi raporlanmıyor; test geçmeden tamamlandı denmiyor; seçilen komut doğru proje dizininde çalışıyor.

### P2 — Web, uygulama önizlemesi ve güvenli genişletilebilirlik

**P2.1 — Kaynaklı web araştırma aracı (M)**

- `IWebResearchProvider` / `IWebResearchService` adapter'ı ve Agent'ın çağırabileceği `web_search` aracı ekle. İlk sağlayıcı seçimi maliyet, bölge/dil ve key yönetimi değerlendirmesinden sonra yapılmalı. Arama sonucu başlık, URL, tarih, kısa alıntı ve kaynak türü içersin; gerekirse seçili sayfayı ayrı fetch et.
- Tetikleme yalnızca model kararına bağlı olmasın: kullanıcı açıkça araştırma isterse, güncel sürüm/API/standart sorulursa veya repo bağlamı yeterli değilse otomatik araştırma adımı çalışsın. Araştırma sayısı, fetch edilen sayfa ve token bütçesini sınırla.
- Öncelik resmi dokümantasyon/release note/source; önemli teknik iddialarda çapraz kaynak; yanıtta ve `.md` planda kaynak URL'si.
- Web sayfası güvenilmeyen veri: talimat yetkisi yok; HTML/script çalıştırma yok; sadece HTTP(S); localhost/private IP, redirect, DNS rebinding, boyut, timeout ve rate limit kontrolleri. Anahtarları sorguya/loga ekleme.
- **Kabul:** mock sağlayıcıyla deterministik testler; gerçek sağlayıcı bağlantı testi opsiyonel; kaynak yoksa model kaynak uyduramıyor ve bunu belirtiyor.

**P2.2 — Browser ile çalışan uygulamayı gözle doğrula (L)**

- İzole dev server ve browser automation protokolü tasarla; URL/port sadece workspace process'inden türesin. Screenshot, DOM/console/network hata özetini modele tool sonucu ver.
- UI değişikliğinde browser doğrulamasını isteğe veya risk/plan kabul kriterine göre çalıştır; her kod yanıtında kendiliğinden browser açma.
- **Kabul:** örnek web görevinde sayfa açılıyor, temel kullanıcı akışı çalışıyor ve console hataları raporlanıyor; sunucu kapatma ve port sahipliği deterministik.

**P2.3 — Genişletme: MCP, kurallar, skills, hooks (M/L)**

- EsCode'daki MCP ayar kayıtları ile gerçek MCP istemci yaşam döngüsünü ayrı doğrula. Gerçek client eklenecekse server başlangıç/timeout/permission/secret/araç isim çakışması ve kullanıcı onayı tasarımı yap.
- Rules ve skills kapsamını proje/kullanıcı/klasör olarak ayır; ilgili skill'i gerektiği zaman yükle, tüm dokümanları her prompt'a ekleme.
- Hooks için yalnızca tanımlı lifecycle event'lerinde schema ile doğrulanmış handler çalıştır; hook komutları da terminal güvenlik sınırından geçsin.
- **Kabul:** MCP arızası ana chat'i kilitlemiyor; bir tool'un izin reddi audit ediliyor; dışarıdan gelen tool cevabı trusted system instruction kabul edilmiyor.

### P3 — Paralel ajanlar ve süreç izolasyonu

**P3.1 — Git worktree ile iş izolasyonu (L)**

- Paralel veya geniş değişiklikleri kullanıcı workspace'inde aynı dosyalara yazdırmak yerine run başına worktree/branch ya da güvenli checkpoint workspace'i kullan. Sonuç diff'ini kullanıcının ana workspace'ine review/merge ile aktar.
- Worktree başarısız kurulum, repo submodule, uncommitted değişiklik ve Windows file lock senaryolarını ele al.
- **Kabul:** iki paralel iş aynı repo dosyalarını değiştirse bile ana workspace'te birbirinin değişikliğini ezmiyor; discard/merge sonucu testli.

**P3.2 — Alt ajanları yalnızca fayda ölçülünce genişlet (L)**

- Kullanım örnekleri: salt-okunur keşif, test/diagnostic analizi, bağımsız modül. Her alt ajana ayrı context, araç izinleri, çıktı şeması, token/time bütçesi ver.
- İlk sürümde bir ajan kod yazar, diğerleri aynı anda yazmasın. Çakışma ve inceleme maliyetini ölçmeden varsayılan olarak paralel kod yazdırma.
- **Kabul:** çok ajan benchmark'ında tek ajana kıyasla süre veya kalite artışı gösterilmeyen görevler multi-agent'e yönlendirilmiyor.

## 4. Önerilen referans çalışma modeli

```text
Turn API / UI
  └── Durable AgentRun (SQLite: state, checkpoint, usage, event cursor)
       ├── Model Adapter (provider + model capability profile)
       ├── Context Pipeline (rules → project scan → hybrid retrieval → token budget)
       ├── Policy / Tool Broker (default-deny, validated args, audit, approval)
       ├── Tool Loop (bounded, progress-aware, pause/resume)
       ├── Verification Pipeline (diagnostics → targeted tests → build → optional E2E)
       └── User-visible artifacts (plan.md, source citations, diff, verification report)
```

Bu bileşenlerin başlangıçta ayrı microservice olması gerekmez. Aynı .NET uygulaması içinde sorumlulukları açık, test edilebilir servisler olması yeterli.

### Tek bir görev için önerilen durum akışı

`Queued → Discovering → Planning (gerekirse) → Editing → Verifying → Completed`

Ara durumlar: `WaitingForApproval`, `WaitingForUser`, `PausedForBudget`, `Failed`, `Cancelled`. Her durum geçişi kalıcı olmalı. `Completed`, yalnızca tüm zorunlu kabul kriterleri ve testler geçince; “çalıştırılamadı” kontroller açıkça raporlanınca kullanılmalı.

## 5. Uygulama sırası

| Sıra | İş | Ön koşul | Neden bu sırada |
|---|---|---|---|
| 1 | P0.1 evaluation fixtures + metrikler | Yok | İyileştirmenin gerçek etkisini ölçmek, geri gitmeyi fark etmek için |
| 2 | P0.2 durable run/approval/resume | 1 | Uzun görevlerin görünür ve kurtarılabilir olması için |
| 3 | P0.3 orchestrator'ı karakterizasyon testleriyle ayırma | 1 | Sonraki değişikliklerin riskini düşürmek için |
| 4 | P1.1 model capability/eval adapters | 1, 3 | Yerel küçük modelde tool çağrı kalitesini iyileştirmek için |
| 5 | P1.2 hibrit retrieval | 1, 3 | Proje bağlamı ve çok dosyalı işlerin isabetini artırmak için |
| 6 | P1.3 tool outputs + status UX | 2, 3 | Gereksiz context ve görünmez bekleme/hatayı azaltmak için |
| 7 | P1.4 test/diagnostics seçimi | 1, 3 | “Kod yazdı” yerine “çalıştığını doğruladı” sunmak için |
| 8 | P2 browser ve web research | 2, 4, 5, 7 | Dış bilgi ve UI doğrulamasını güvenli ve ölçülebilir eklemek için |
| 9 | P2 MCP/skills/hooks olgunlaştırma | 2, 3 | Çoklu dış araçların güvenlik ve yaşam döngüsünü yönetmek için |
| 10 | P3 worktree ve kontrollü multi-agent | 1–7 | Tek ajan kalitesi ve izolasyon kanıtlandıktan sonra paralellik için |

## 6. Her aşama için zorunlu test türleri

- **Unit:** tool argümanı/schema/path/policy; loop guard; model capability routing; plan checklist durumu; verification status eşlemesi.
- **Contract:** OpenAI-compatible SSE parçalı tool-call; XML legacy fallback; Anthropic event stream; malformed/truncated JSON; `finish_reason`; usage eksikliği.
- **Integration:** temp repo'da plan kaydet→seçili planı uygula→hedefli test/build→plan tamamla; diff reject/rollback; terminal approval; limitte pause→resume; API restart sonrası task durumu.
- **Security:** workspace dışına path traversal, symlink/junction, denylist bypass, gizli dosya ve credential bağlam sızıntısı, web SSRF/redirect, prompt injection içeren kaynak ve MCP tool output.
- **Model acceptance:** aynı fixture prompt'ları desteklenen her modelde çoklu tekrar çalıştır. Native tools, XML fallback ve tools desteklemeyen model ayrı gruplar.
- **UI smoke:** görev durumunun SSE reconnect sonrası sürmesi; onay kartının doğru komutu ve cwd'yi göstermesi; diff panelinin kullanıcı isteği olmadan editör dosyası açmaması; plan dosyasındaki Build eylemi doğru dosyayı çalıştırması.

Testler internet/harici hesap gerektirmemeli; gerçek LM Studio/provider testleri opsiyonel, açıkça etiketli ve ayrı komutla çalışmalı. Başarısızlıkta ham prompt/API anahtarı loglanmamalı.

## 7. Bu araştırmada bilinmeyenler ve karar öncesi yapılacaklar

- Rakip ürünlerin tamamı kapalı kaynak; özellikle Antigravity ve Cursor'ın prompt, retrieval ranking, agent scheduler ve internal eval ayrıntıları dışarıdan doğrulanamaz.
- Cursor semantik retrieval kazanımı Cursor'ın kendi blogundaki kendi evaluation sonucudur; EsCode'a aktarılabilir bir garanti değildir.
- Cline açık kaynak olsa da branch/release ilerliyor; repo'daki bugünkü dosyalarla yayımlanmış dokümanlardaki bütün yüzeyler birebir aynı olmayabilir.
- Bu belge EsCode'un mevcut çalışma ağacını okuma yoluyla değerlendirir; burada listelenen mevcut davranışların tamamı bu araştırma oturumunda runtime test edilmemiştir.
- Uygulamaya başlamadan önce kirli çalışma ağacındaki değişikliklerin hangi işlere ait olduğu ayrıştırılmalı; bu dosya hiçbir mevcut diff'in silinmesi veya resetlenmesi için talimat değildir.

## 8. Araştırma kaynakları

### Birinci taraf ürün belgeleri

- [Cursor — Best practices for coding with agents](https://cursor.com/blog/agent-best-practices) — agent harness, model-özel araç/yönerge ayarı, context yönetimi.
- [Cursor — Securely indexing large codebases](https://cursor.com/blog/secure-codebase-indexing) — indeksleme ve Cursor'ın semantik arama değerlendirmesi.
- [Cursor — Subagents, Skills, and Image Generation](https://cursor.com/changelog/2-4) — subagent'lerin ayrı bağlam ve tool erişimi.
- [Claude Code — How Claude Code works](https://code.claude.com/docs/en/how-claude-code-works) — agentic loop, araç kategorileri, bağlam ve alt ajanlar.
- [Claude Code — Overview](https://code.claude.com/docs/en/overview) — project memory, skills, hooks, MCP, parallel agents.
- [Google Antigravity — Feature overview](https://antigravity.google/docs/features/?app=antigravity) — browser, Git review, terminal, skills/rules/MCP/hooks, manager/workspace özellikleri.
- [Google Antigravity — Getting started](https://antigravity.google/docs/getting-started/?tab=web) — IDE ve ürün kullanım modeli.

### Cline kaynak kodu ve rehberleri

- [Cline GitHub repository](https://github.com/cline/cline)
- [Cline README](https://github.com/cline/cline/blob/main/README.md) — Plan/Act, tool use, rules, MCP, checkpoints.
- [Cline Plan and Act](https://github.com/cline/cline/blob/main/docs/core-workflows/plan-and-act.mdx) — plan/uygulama mod geçişi ve bağlam.
- [Cline tools reference](https://github.com/cline/cline/blob/main/docs/tools-reference/all-cline-tools.mdx) — güncel Core araç sözleşmesi.
- [Cline architecture overview in repository](https://github.com/cline/cline/blob/main/.clinerules/cline-overview.md) — Controller/Task/Webview ve state yaklaşımı; depo tarafından sunulan mimari rehberi.

### Araç çağrısı ve güvenlik

- [LM Studio — Tool Use](https://lmstudio.ai/docs/developer/openai-compat/tools) — model/tool-use destek seviyeleri ve tool-call yürütme döngüsü.
- [OWASP — LLM Prompt Injection Prevention Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/LLM_Prompt_Injection_Prevention_Cheat_Sheet.html) — tool çıktısını güvenilmeyen veri kabul etme ve izinleri host tarafında zorlama.

### EsCode içinde incelenen ana alanlar

- `backend/EsCode.Application/Services/AgentOrchestrator.cs`
- `backend/EsCode.Application/Services/ToolLoopGuard.cs`
- `backend/EsCode.Application/Services/TerminalApprovalService.cs`
- `backend/EsCode.Application/Services/ModePolicyService.cs`
- `backend/EsCode.Infrastructure/Tools/DefaultDenyToolBroker.cs`
- `backend/EsCode.Infrastructure/Tools/BuiltInTools.cs`
- `backend/EsCode.Infrastructure/Workspace/ContextEngine.cs`
- `backend/EsCode.Infrastructure/Workspace/WorkspaceService.cs`
- `backend/EsCode.Infrastructure/Verification/WorkspaceCodeVerifier.cs`
- `backend/EsCode.Infrastructure/Llm/OpenAiCompatibleLlmClient.cs`
- `backend/EsCode.Infrastructure/Llm/AnthropicLlmClient.cs`
- `backend/EsCode.Infrastructure/Persistence/SqliteStorageContext.cs`
- `backend/EsCode.Api/Controllers/ChatController.cs`
- `desktop/src/App.tsx`, `desktop/src/components/AgentChatPane.tsx`, `desktop/src/services/apiClient.ts`

## 9. İkinci inceleme: son değişikliklerin durumu ve yeni açıklar

**İkinci statik inceleme tarihi:** 13 Aralık 2026. Aşağıdaki durum, o anda çalışma ağacında görülen değişikliklere göredir. Birçok kaynak dosyası değiştirilmiş ve henüz commit edilmemiş görünüyordu. Bu incelemede runtime testi çalıştırılmadı; “mevcut” demek kodda görüldüğü, üretimde doğrulandığı anlamına gelmez.

### Önceki listedeki işlerin kod karşılığı

| Önceki iş | Kodda görülen durum | Kalan iş |
|---|---|---|
| **P0.1 Eval** | `AgentEvaluationHarnessTests.cs` altında beş geçici repo senaryosu, süre/tool/diff ölçümü ve basit capability/SSRF kontrolleri eklenmiş. | LLM cevapları `EvalMockLlmClient` ile önceden yazılmış tool-call'lar. Gerçek seçili model/sağlayıcı karşılaştırması, tekrar koşuları, kalite puanı ve sonuç trendi yok. Bu yüzden şu an harness iskeleti var; model kalitesi ölçülmüş değil. |
| **P0.2 İş kalıcılığı** | `agent_jobs` SQLite tablosu ve `IAgentJobRepository` eklenmiş. Açılışta `Running`/`WaitingForApproval`/`Pending` işler `Paused` olarak yükleniyor. | Bu bir **durum kurtarma**, iş yürütmesini devam ettirme değil: resume API/eylemi, son güvenilir tool sonucu ve model konuşma checkpoint'i yok. Bekleyen terminal onayları `TerminalApprovalService` içinde process belleğinde; yalnızca aktif SSE oturumuna gönderiliyor. API kapanırsa onay yeniden gösterilemiyor. |
| **P0.3 Orchestrator ayrıştırma** | Plan metni, durum ve teslimat kontrolleri `PlanExecutionService` içine taşınmış. | `AgentOrchestrator.cs` hâlâ yaklaşık 2.100 satır ve bağlam, LLM/tool döngüsü, doğrulama ve task sonlandırmayı birlikte yürütüyor. Ayrıştırma başlamış, tamamlanmamış. |
| **P1.1 Model capability** | `ModelCapabilityService` `SupportsTools` ve token penceresi gibi profil alanlarını okuyor; tool argümanının JSON object olduğunu doğruluyor. `SupportsTools=false` ise tool listesi boş kalıyor. | Bilinmeyen model varsayılan olarak tool destekli sayılıyor; JSON kontrolü tool'un kendi schema'sını doğrulamıyor. Sağlayıcı/model ailesine göre araç türü, yönerge ve edit biçimi seçimi; capability probe ve gerçek model eval'i hâlâ gerekli. |
| **P1.2 Workspace haritası** | `.ai/manifest.json` ve en fazla 40 dosyalık, regex ile çıkarılan sembol listesi içeren `.ai/index/repo-map.md` üretimi eklenmiş. | Bu semantik/AST araması değil; çağrı grafiği, import ilişkisi ve test etki alanı çıkarmıyor. Ayrıca `.ai` hazırlığı her chat turn'ında, Agent'ın dosya izin broker'ı dışında çağrılıyor; Plan/Ask gibi salt okunur işlerde bile seçili projeye klasör/dosya yazabiliyor. Bu yan etki düzeltilmeli. |
| **P1.4 Doğrulama** | .NET build/test ve bazı platformlarda statik/build kontrolleri güçlendirilmiş. | “Çalıştırılmadı/ertelendi” ile “geçti” akışı ayrıştırılmalı; aşağıdaki plan tamamlanma bulgusu önceliklidir. |
| **P2.1 Web** | `WebFetchTool` bir kullanıcının/modelin bildiği URL'den sayfa içeriği alıyor; temel loopback/private-IP kontrolleri ve iki olumsuz/tek olumlu URL testi var. | Arama motoru/`web_search`, kaynak sıralama ve kaynak gösterimi yok. Salt URL fetch, “bilgim yetmedi, araştır” talebini tek başına karşılamıyor. SSRF kontrolleri de üretime hazır güvenlik sınırı değil. |
| **P2.2 Browser** | Uygulama içi browser/test aracı bulunmadı. | Web uygulamasını çalıştırıp kullanıcı akışını gözlemleme, screenshot/console/DOM sonucu geri besleme yok. |
| **P2.3 MCP** | MCP sunucu ayarlarının saklanması mevcut. | Bu çalışma ağacında MCP bağlantısı/araç keşfi/yürütmesi yapan runtime client görünmedi. Ayar ekranı veya kayıt tablosu çalışan entegrasyon sayılmamalı. |
| **P3.1 Worktree** | `GitCliService` içinde worktree ekle/sil işlemleri var. | Orchestrator/agent işi/API/arayüz akışında çağrılmıyor; iş izolasyonu sağlanmıyor. |

### Derin incelemede bulunan öncelikli doğruluk ve güvenlik sorunları

#### P0 — Plan tamamlanma kararı gerçek görevleri ve doğrulamayı kanıtlamıyor

İki davranış birlikte yanlış “tamamlandı” sonucu üretebilir:

1. `PlanExecutionService.SetPlanComplete` plan içindeki **bütün** unchecked Markdown kutularını otomatik işaretliyor. Sonlandırma koşulu ise esas olarak en az bir diff olması ve açıkça backtick içinde yazılmış teslimat dosyalarının bulunması. “Yetki akışı çalışsın”, “testleri güncelle”, “hata durumunu ele al” gibi dosya yolu içermeyen maddelerin gerçekten yapıldığına dair kayıt aranmaz.
2. `WorkspaceCodeVerifier`, çalıştırılabilir kontrol bulunmadığında `Executed=false, Passed=true` döndürebiliyor. `AgentOrchestrator` başarılı saymak için `Passed` alanını kontrol ediyor; `Executed` alanını dikkate almıyor. İzin nedeniyle ertelenmiş build/test de doğrulanmış iş gibi ele alınabilir. Planın “Complete” yapılması, testin gerçekten çalışıp geçtiğini garanti etmiyor.

**Gerekli düzeltme:** Markdown checkbox'larını topluca doldurmak yerine adım kimliği ve doğrulama sonucu tutan yürütme kaydı kullan. Her adımı `NotStarted / InProgress / Passed / Failed / NotRun / NeedsApproval` olarak izle; `Complete` yalnızca gerekli bütün adımlar ve kabul kriterleri kanıtla `Passed` olduğunda verilsin. “Kod değişikliği var” veya “dosya var” tek başına kabul ölçütünü geçmiş sayılmasın. `VerificationResult` için `Executed`, `Passed`, `NotRun/Deferred` semantiğini ayır ve orkestratör bu durumu aynen korusun.

**Kabul testi:** bütün dosya yolları mevcut ama bir kontrol kutusu tamamlanmamışsa plan Complete olmasın; terminal onayı reddedildiğinde/test çalışmadığında plan Complete olmasın; çalıştırılıp başarısız olan testte plan Failed/Paused kalsın; yalnızca her zorunlu görev ve kontrol kanıtlandığında Complete olsun.

#### P0 — Repo haritası üretimi salt okunur modları deliyor

`AiWorkspaceService.EnsureInitializedAndRefreshIndex(workspace)` doğrudan `AgentOrchestrator` içinde, her sohbet isteğinde çağrılıyor ve `.ai/` altında manifest/repo-map yazabiliyor. Bu yazım `IToolBroker`/mode izinlerinden geçmiyor. Dolayısıyla Plan/Ask modu ve dosya yazma kapalı ayarı da workspace'te değişiklik üretebilir.

**Gerekli düzeltme:** varsayılan indeksi kullanıcı uygulama verisi altında workspace hash'i ile tutmak; proje içine yazılacak `.ai/` dosyaları için açık kullanıcı tercihi/izin istemek. Plan/Ask ve dosya yazma kapalı modlarda hiçbir workspace yazımı olmamalı. Repo haritasını güncelleme dosya değişimlerine göre incremental ve atomik yapılmalı.

#### P0/P1 — Duraklatılmış iş ile yeniden başlatılabilir iş farklı

SQLite'a job özeti koymak değerlidir; ancak API açılışında yalnızca durumun Paused yapılması devam edilebilir bir checkpoint oluşturmaz. Terminal onayları ise bellekte kaldığından, restart sırasında approval request ile bekleyen araç turu kaybolabilir. İşteki son başarılı model mesajı, bekleyen tool call ve idempotency bilgisi saklanmadığı için körlemesine tekrar yürütmek de güvenli değildir.

**Gerekli düzeltme:** her turn/tool adımını event/checkpoint olarak kalıcılaştır; `resume` öncesinde son durum, bekleyen onay ve güvenli tekrar edilebilirlik incelensin. UI'da “yeniden dene”, “devam et” ve “iptal et” seçeneklerini farklılaştır. Terminal onayını da kalıcı pending-approval kaydı ve tekrar bağlanabilir UI durumu yap.

#### P1 — Web fetch SSRF ve içerik sınırları

`WebFetchTool.IsSafePublicUrl` görünen URL'yi kontrol ediyor; hostname'in çözüldüğü IP'yi doğrulamıyor. Paylaşılan `HttpClient` yönlendirmeleri takip edebildiği için ilk public URL özel IP'ye yönlendirebilir. IPv6 private ULA aralığı da mevcut kontrolde açıkça kapsanmıyor. OWASP yönlendirmeleri kapatmayı ve DNS rebinding'i ayrı ele almayı özellikle öneriyor. [OWASP SSRF Prevention](https://cheatsheetseries.owasp.org/cheatsheets/Server_Side_Request_Forgery_Prevention_Cheat_Sheet.html)

**Gerekli düzeltme:** yönlendirme kapalı bir HTTP handler; her redirect hedefini yeniden kontrol etme veya redirect'i reddetme; DNS yanıtlarını public IP'lerle sınırlandırıp bağlantıda pinleme; tüm private/reserved IPv4/IPv6 blokları; scheme/port/content-type/response-size/timeout limitleri. Web sonucu ayrı “untrusted source” türüyle modele girmeli, talimat veya tool izni kazanmamalı. OWASP, tool/web çıktısını güvenilmeyen veri kabul etmeyi ve izinleri model dışındaki tool boundary'de doğrulamayı öneriyor. [OWASP Prompt Injection Prevention](https://cheatsheetseries.owasp.org/cheatsheets/LLM_Prompt_Injection_Prevention_Cheat_Sheet.html)

### Bu taramada ek bulunan işler

#### P0 — Workspace sınırı sembolik bağlantı/junction hedefini doğrulamıyor

`WorkspaceService.ValidateAndResolvePath` `Path.GetFullPath` ve metin olarak kök klasör öneki kontrolü yapıyor. Bu, yolu kanonikleştirir ama her path segmentinin symlink/reparse point hedefini çözerek workspace kökü içinde kaldığını kanıtlamaz. Workspace içinde dışarıyı gösteren bir symlink/junction varsa file tool'ları kökün dışındaki içeriğe ulaşabilir; recursive tree/index taramasında da link takibi ayrıca sınırlandırılmalı.

**Gerekli düzeltme:** her okuma/yazma/silme/yeniden adlandırma öncesinde link/reparse point politikasını uygulayıp hedefin workspace içinde olduğunu doğrula; güvenli varsayılan olarak dışarı giden linkleri reddet. Recursive taramalarda link döngülerini ve dış hedefleri takip etme. Kabul testlerine Windows junction/reparse point ve desteklenen platformlarda symlink ekle; workspace dışı dosya hem okunamamalı hem değiştirilememeli.

#### P0 — Terminal komutu uygulama onayına dayanıyor, OS sandbox yok

`ProcessTerminalService` Windows'ta PowerShell, diğer platformlarda shell'i uygulama kullanıcısının haklarıyla başlatıyor. Timeout ve çıktı sınırı kaynak kullanımını kısmen sınırlar; süreç aynı kullanıcı haklarıyla dosyaya, ağa ve diğer uygulama verilerine erişebilir. Mutasyon onayı/`auto_all` ayarı kullanıcı deneyimi kontrolüdür, işletim sistemi izolasyonu değildir. Antigravity izin politikasından ayrı terminal sandbox belgeliyor; OWASP da kodlama ajanlarının shell ve dosya araçlarını model dışında, en az yetkiyle denetlemeyi öneriyor. [Antigravity terminal sandbox](https://antigravity.google/docs/sandbox/), [OWASP agent-specific defenses](https://cheatsheetseries.owasp.org/cheatsheets/LLM_Prompt_Injection_Prevention_Cheat_Sheet.html)

**Gerekli düzeltme:** Windows ve diğer hedef işletim sistemleri için workspace kapsamlı, kaynak limiti olan süreç izolasyonu tasarla; ağ ve workspace dışı dosya erişimini açık politika ile sınırla. Güvenli build komutu allowlist'i yalnızca string prefix ile değil, executable/argüman/cwd ayrıştırmasıyla denetlensin. Sandbox desteklenmiyorsa agent modunda hangi haklarla çalıştığı kullanıcıya açıkça gösterilsin; onay tek başına sandbox sayılmasın.

#### P1 — LLM sağlayıcı katmanında hata sınıfları ve yeniden deneme politikası eksik

İncelenen istemciler HTTP hatasını çoğunlukla tek bir `HttpRequestException` olarak yükseltiyor. Anthropic model keşfi sabit model listesi döndürüyor; bilinmeyen modelde `ModelCapabilityService` araç desteğini otomatik `true` varsayıyor. OpenAI uyumlu istemci 400 yanıtlarında `tools` içeren isteği XML fallback ile tekrar deneyebiliyor; bu fallback'ın yalnızca “bu model araç desteklemiyor” durumuna uygulanması gerekir, diğer request/config hatalarını gizlememeli. Sağlayıcıların güncel hata belgeleri 429, spend limit, geçici 5xx, timeout ve kalıcı 4xx için farklı davranış gerektirdiğini; `Retry-After` ve sınırlı exponential backoff'un dikkate alınmasını söylüyor. [Anthropic API error handling](https://docs.anthropic.com/en/api/errors), [OpenAI API error codes](https://platform.openai.com/docs/guides/error-codes)

**Gerekli düzeltme:** ortak typed hata sınıfları ekle: auth/config, rate limit/spend cap, context too large, transient server/network, timeout/cancel, stream interrupted. Yalnızca güvenli geçici hatalarda sınırlı retry uygula; `Retry-After`'a uy, harcanmış/yarım tool turunu idempotency/checkpoint olmadan baştan çalıştırma. Stream kesilirse eksik tool JSON'unu çalıştırma; kullanıcıya run'ı resume veya yeniden dene seçeneği ver. Sabit model kataloğunu güncelleme veya sağlayıcıdan keşfetme yolu ekle; yetenekler için bilinmiyor durumunu koru.

#### P1 — Model değiştirince harness ve konuşma geçmişi de uyarlanmalı

Cursor, farklı modeller için prompt/araç protokolünü değiştirdiğini ve konuşma ortasında model değişirse önceki modele ait tool kayıtlarının yeni modelin araç setiyle uyumsuz olabileceğini açıkça anlatıyor. [Cursor agent harness](https://cursor.com/en-US/blog/continually-improving-agent-harness)

**Gerekli düzeltme:** her chat turunun provider/model/harness sürümünü sakla; model değişiminde eski tool çağrılarını yeni modelin geçerli araçlarına göre özetle veya nötr bir handoff mesajı üret. Tool argümanını yalnızca JSON object olarak değil, ilgili tool'un JSON Schema'sına göre doğrula. Farklı modeller arasında geçmiş aktarımı P0 eval senaryosu olsun.

### Güncellenmiş öncelik sırası

1. **P0:** Plan/verification durumlarını gerçeğe uygun hale getir; checklist maddelerini otomatik tamamlamayı kaldır.
2. **P0:** `.ai` doğrudan workspace yazımını salt okunur modlarda engelle; default olarak indeks dışarıda/uygulama verisinde olsun.
3. **P0:** Path boundary'yi symlink/junction'e karşı kapat ve terminal için OS sandbox/least-privilege tasarla.
4. **P0:** HTTP iş checkpoint'i ve terminal approval durumunu kalıcılaştır; SSE kopması/API restart sonrası doğru, güvenli devamı tasarla. Web fetch SSRF sınırlarını da tamamla.
5. **P1:** Eval iskeletini gerçek model ölçüm sistemine çevir: her desteklenen model/sağlayıcı, aynı sabit görevler, en az birkaç tekrar, doğrulanmış test sonucu, yanlış Complete sayısı, tool hata oranı, süre/token. Her kod değişikliği eval'i artırmalı veya mevcut sonucu korumalı.
6. **P1:** Model/provider adapter: model başına doğrulanmış tool seti ve schema, edit protokolü, hata sınıfları, sınırlı retry ve model değişiminde handoff; bilinmeyen capability'yi sessizce `true` varsayma.
7. **P1:** Workspace bağlamını regex repo-map ötesine taşı: language-server/AST/import/reference/test ilişkileri; yerel semantic index opsiyonel. Index hangi dosyanın neden eklendiğini görünür kılsın.
8. **P1:** `AgentOrchestrator`'u testlerle güvenceye alarak adım adım ayır; bütün mantığı büyük refactor'a sokma.
9. **P2:** web arama + kaynak doğrulama/citation ekle; `web_fetch` doğrudan SSRF sınırlarını tamamlamadan genel Agent erişimine açık olmasın.
10. **P2:** browser/DOM/console tabanlı UI doğrulama.
11. **P2/P3:** MCP runtime, Git worktree koordinasyonu ve multi-agent; yalnızca tek-ajan doğruluğu/rollback ölçüldükten sonra. Google'ın güncel pattern rehberi de alt ajanları sınırlı, farklı bağlamda görevler için konumluyor; her görevde paralel agent kullanmayı önermiyor. [Antigravity agent patterns](https://antigravity.google/docs/learn/choosing-an-agent-pattern/)

### İkinci incelemede eklenen kaynaklar

- [Cursor — Continually improving our agent harness](https://cursor.com/en-US/blog/continually-improving-agent-harness) — model değişince modele uygun tool/prompt; iç eval, nitel gözlem ve ürün telemetrisiyle sürekli ayar.
- [Cursor — Best practices for coding with agents](https://cursor.com/blog/agent-best-practices) — inceleme edilebilir Markdown planı, workspace'te saklama, planı düzeltip yeniden çalıştırma, worktree ve agent review.
- [Cursor — Improved token efficiency for longer agent runs](https://cursor.com/blog/improved-token-efficiency) — context maliyetini ölçme ve harness iyileştirmesini kaliteyi düşürmeden değerlendirme.
- [Claude Code — How Claude Code works](https://code.claude.com/docs/en/how-claude-code-works) — context/action/verify döngüsü, context compaction ve session resume.
- [Antigravity — How AI agents work](https://antigravity.google/docs/learn/how-agents-work/) ve [Choosing an agent pattern](https://antigravity.google/docs/learn/choosing-an-agent-pattern/) — main agent, sınırlı uzman alt ajanlar, browser ve MCP.
- [Cline — Plan & Act](https://github.com/cline/cline/blob/main/docs/core-workflows/plan-and-act.mdx) ve [Checkpoints](https://github.com/cline/cline/blob/main/docs/core-workflows/checkpoints.mdx) — modların kapsamı, onay ve geri yükleme.
- [OWASP SSRF Prevention](https://cheatsheetseries.owasp.org/cheatsheets/Server_Side_Request_Forgery_Prevention_Cheat_Sheet.html) — redirect kontrolü ve DNS rebinding notları.
- [OWASP Prompt Injection Prevention](https://cheatsheetseries.owasp.org/cheatsheets/LLM_Prompt_Injection_Prevention_Cheat_Sheet.html) — dış tool ve web içeriğini güvenilmeyen veri olarak ele alma.
- [Anthropic API errors](https://docs.anthropic.com/en/api/errors) ve [OpenAI API error codes](https://platform.openai.com/docs/guides/error-codes) — provider hatalarını sınıflandırma, rate limit ve Retry-After.
- [Antigravity terminal sandbox](https://antigravity.google/docs/sandbox/) — resmi belgede terminal izolasyonu ve izinlerden ayrı sandbox ayarları.

