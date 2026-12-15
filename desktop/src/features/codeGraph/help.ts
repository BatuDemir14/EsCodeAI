import type { CodeGraphDirection } from './types';

/**
 * Every explanation the code graph view shows in tooltips and in its guide, in one place, so each control says
 * in one plain sentence what it does.
 */
export const HELP = {
  search: 'Kodda geçen bir sınıf, fonksiyon, dosya ya da kavram adı yazın; eşleşen dosyalar ve bağlantıları çizilir.',
  depth: 'Başlangıç dosyasından kaç adım uzaklıktaki bağlantıların gösterileceği (1: yalnızca doğrudan bağlılar).',
  direction: 'Hangi yöndeki bağlantıların izleneceği: kullananlar, kullandıkları ya da ikisi.',
  submit: 'Aramayı çalıştırır ve sonucu grafik olarak çizer.',
  ask: 'Grafikteki kod hakkında seçili modele soru sorun; yanıt grafikte vurgulanır.',
  guide: 'Kod Grafiğinin ne işe yaradığını ve örnek kullanımları gösterir.',
  close: 'Kod Grafiğini kapatır; grafik saklanır ve yeniden açınca geri gelir.',
  undo: 'Son “+” ile ekleme ya da “×” ile çıkarma işlemini geri alır.',
  reset: 'Eklediğiniz ve çıkardığınız dosyaları bırakıp grafiği arama sonucuna döndürür.',
  expand: 'Bu dosyanın doğrudan bağlı olduğu ve onu kullanan dosyaları grafiğe ekler.',
  expandDone: 'Bu dosyanın tüm komşuları zaten grafikte; “+” yeni dosya eklemez.',
  remove: 'Bu dosyayı ve yalnızca onun üzerinden eklenmiş dosyaları grafikten çıkarır (koddan silmez).',
  nodeOpen: 'Tıklayın: dosyayı editörde bu satırda açar.',
  nodeSelect: 'Tıklayın: dosyayı bir sonraki sorunun odağı olarak seçer.',
  list: 'Grafikteki dosyaların katmanlara göre yazılı listesi; her satır neyi kullandığını ve kimin kullandığını söyler.',
  zoomIn: 'Grafiği yakınlaştırır (klavye: +).',
  zoomOut: 'Grafiği uzaklaştırır (klavye: -).',
  fit: 'Tüm grafiği pencereye sığdırır (klavye: 0).',
  crossRoot: 'Kesikli çizgi: bağlantı çalışma alanının iki farklı kök klasörü arasındadır.'
} as const;

export const DIRECTION_OPTIONS: { value: CodeGraphDirection; label: string; help: string }[] = [
  { value: 'both', label: 'İki yön', help: 'Hem bu kodu kullananları hem de bu kodun kullandıklarını gösterir.' },
  {
    value: 'dependencies',
    label: 'Giden: kullandıkları',
    help: 'Yalnızca bu kodun kullandığı (bağımlı olduğu) dosyaları gösterir.'
  },
  {
    value: 'dependents',
    label: 'Gelen: kullananlar',
    help: 'Yalnızca bu kodu kullanan dosyaları gösterir; bir değişikliğin neyi etkileyeceğini görmek için.'
  }
];

/** What each edge kind means, in plain words. */
export const EDGE_KIND_HELP: Record<string, string> = {
  imports: 'İçe aktarır: dosya diğer dosyayı import/using ile yükler.',
  calls: 'Çağırır: dosyadaki kod diğer dosyadaki bir fonksiyonu ya da metodu çalıştırır.',
  references: 'Kullanır: dosya diğer dosyadaki bir türü ya da adı kullanır (ör. parametre, alan tipi).',
  inherits: 'Türetilir: sınıf diğer dosyadaki bir sınıftan türetilir (extends).',
  implements: 'Uygular: sınıf diğer dosyadaki bir arayüzü uygular (implements).'
};

export const edgeKindHelp = (kind: string): string => EDGE_KIND_HELP[kind] ?? `${kind} türünde bağlantı.`;

/** A concrete thing to do with the graph; clicking it fills the search (or the question) box. */
export interface GraphExample {
  title: string;
  hint: string;
  /** Fills the search with these settings… */
  search?: { query: string; depth: number; direction: CodeGraphDirection };
  /** …or opens "Modele sor" with this question. */
  question?: string;
}

export const GRAPH_EXAMPLES: GraphExample[] = [
  {
    title: 'Bir servisin kimler tarafından çağrıldığını görmek',
    hint: 'Yön: gelen, derinlik 1 — ör. “PaymentService”',
    search: { query: 'PaymentService', depth: 1, direction: 'dependents' }
  },
  {
    title: 'Bir değişikliğin neyi etkileyeceğini görmek',
    hint: 'Yön: gelen, derinlik 2 — değiştireceğiniz sınıfın adını yazın',
    search: { query: 'PaymentRepository', depth: 2, direction: 'dependents' }
  },
  {
    title: 'Bir dosyanın bağımlılıklarını görmek',
    hint: 'Yön: giden, derinlik 1 — ör. “PaymentController”',
    search: { query: 'PaymentController', depth: 1, direction: 'dependencies' }
  },
  {
    title: 'Bir kavramın katmanlardan geçişini görmek',
    hint: 'İki yön, derinlik 2 — ör. “payment” (UI → API → servis → veri)',
    search: { query: 'payment', depth: 2, direction: 'both' }
  },
  {
    title: 'Modele sor: “PaymentService nereye bağlı, ne yapıyor?”',
    hint: 'Önce arayın, bir dosyaya tıklayıp seçin, sonra sorun',
    question: 'PaymentService nereye bağlı, ne yapıyor?'
  }
];
