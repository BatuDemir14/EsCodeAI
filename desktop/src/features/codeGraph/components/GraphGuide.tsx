import React from 'react';
import { Lightbulb, X } from 'lucide-react';
import { useCodeGraphAskStore } from '../ask/store';
import { GRAPH_EXAMPLES, type GraphExample } from '../help';
import { useCodeGraphStore } from '../store';

/** Fills the search (with its depth and direction) or opens "Modele sor" with the example's question. */
export function applyExample(example: GraphExample): void {
  const graph = useCodeGraphStore.getState();
  graph.setGuideOpen(false);
  if (example.search) {
    graph.setQuery(example.search.query);
    graph.setDepth(example.search.depth);
    graph.setDirection(example.search.direction);
    document.querySelector<HTMLInputElement>('.cg-search > input')?.focus();
  } else if (example.question) {
    const ask = useCodeGraphAskStore.getState();
    if (!ask.panelOpen) ask.togglePanel();
    ask.setQuestion(example.question);
  }
}

/** The examples as buttons; used by the guide and by the empty state. */
export const GraphExamples: React.FC = () => (
  <ul className="cg-examples" aria-label="Örnek kullanımlar">
    {GRAPH_EXAMPLES.map((example) => (
      <li key={example.title}>
        <button
          type="button"
          className="cg-example"
          title={
            example.search
              ? `Arama kutusunu “${example.search.query}” ile doldurur; adı kendi kodunuzdaki bir adla değiştirip Ara’ya basın.`
              : 'Soru panelini açar ve soruyu kutuya yazar.'
          }
          onClick={() => applyExample(example)}
        >
          <strong>{example.title}</strong>
          <span>{example.hint}</span>
        </button>
      </li>
    ))}
  </ul>
);

/**
 * "Nasıl kullanılır": what the code graph is for and concrete things to do with it. Opens by itself the first
 * time the view opens, and from the "?" button afterwards.
 */
export const GraphGuide: React.FC = () => (
  <section className="cg-guide" aria-label="Kod Grafiği nasıl kullanılır">
    <header>
      <Lightbulb size={14} aria-hidden="true" />
      <h3>Kod Grafiği nasıl kullanılır?</h3>
      <button
        type="button"
        className="icon-btn"
        title="Rehberi kapatır; “?” düğmesiyle yeniden açabilirsiniz."
        aria-label="Rehberi kapat"
        onClick={() => useCodeGraphStore.getState().setGuideOpen(false)}
      >
        <X size={14} />
      </button>
    </header>
    <p>
      Kod Grafiği, projenizdeki bir sınıfın ya da kavramın hangi dosyalarla bağlantılı olduğunu katmanlara (arayüz, API,
      servis, veri…) ayrılmış bir çizim olarak gösterir. Bir değişikliğe başlamadan önce neyin neyi kullandığını görmek
      için kullanın.
    </p>
    <ol className="cg-guide-steps">
      <li>Arama kutusuna kodda geçen bir ad yazın ve “Ara”ya basın.</li>
      <li>“Derinlik” kaç adım uzağa bakılacağını, “Yön” kullananları mı yoksa kullanılanları mı göreceğinizi seçer.</li>
      <li>Bir dosyaya tıklayınca editörde açılır; “+” komşularını ekler, “×” grafikten çıkarır.</li>
      <li>“Geri al” son eklemeyi ya da çıkarmayı geri alır; “Grafiği temizle” arama sonucuna döner.</li>
      <li>“Modele sor” ile grafikteki kod hakkında soru sorun; yanıttaki dosyalar grafikte vurgulanır.</li>
    </ol>
    <h4>Örnekler (tıklayınca kutuyu doldurur)</h4>
    <GraphExamples />
  </section>
);
