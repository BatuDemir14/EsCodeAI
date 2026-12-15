import React, { useEffect, useMemo } from 'react';
import { RotateCcw, Undo2 } from 'lucide-react';
import { useCodeIndexStore } from '../../codeIndex/store';
import { useWorkspaceRoots } from '../../explorer/store';
import { answerHighlight } from '../ask/answerView';
import { GraphAskPanel } from '../ask/GraphAskPanel';
import { latestAnswer, useCodeGraphAskStore } from '../ask/store';
import { nodeCount, truncationNotes } from '../graphData';
import { HELP } from '../help';
import { openGraphNode, useCodeGraphStore } from '../store';
import type { CodeGraphNode } from '../types';
import { CodeGraphHeader } from './CodeGraphHeader';
import GraphCanvas from './GraphCanvas';
import { GraphExamples, GraphGuide } from './GraphGuide';
import { GraphLayerList } from './GraphLayerList';
import { GraphLegend } from './GraphLegend';

/** What the body shows when there is no drawing: why, and what to do about it. */
const GraphNotice: React.FC<{ children: React.ReactNode; role?: 'status' | 'alert' }> = ({
  children,
  role = 'status'
}) => (
  <div className="cg-notice" role={role}>
    {children}
  </div>
);

/**
 * "Kod Grafiği": search a concept or symbol and explore the files connected to it, grouped into inferred
 * layers. Loaded lazily (see App). Clicking a file opens it in the editor and closes the view; the graph is
 * kept, so the view shows it again when reopened. "+" adds a file's neighbours, "×" takes a file out again,
 * "Geri al" and "Grafiği temizle" undo; "Modele sor" asks the model about what is on screen.
 */
const CodeGraphView: React.FC = () => {
  const roots = useWorkspaceRoots();
  const { graph, status, error, expandingId, guideOpen, undoStack, baseGraph, notice, exhaustedIds } =
    useCodeGraphStore();
  const exhausted = useMemo(() => new Set(exhaustedIds), [exhaustedIds]);
  const { closeView, expand, removeNode, undo, resetGraph } = useCodeGraphStore.getState();
  const showRoots = roots.length > 1;
  const { panelOpen: asking, selectedId, entries } = useCodeGraphAskStore();
  const answered = latestAnswer(entries);
  const highlight = useMemo(
    () => (graph && answered ? answerHighlight(graph, answered.response!.answer!, answered.focusId) : null),
    [graph, answered]
  );

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') closeView();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [closeView]);

  const openNode = (node: CodeGraphNode) => {
    // While asking, a click picks the file the next question is about.
    if (asking) return useCodeGraphAskStore.getState().selectNode(node.id);
    openGraphNode(node);
    closeView();
  };
  const buildIndexes = () => {
    const index = useCodeIndexStore.getState();
    for (const root of roots) void index.build(root.path, false);
  };
  const onExpand = (node: CodeGraphNode) => void expand(node.id);
  const onRemove = (node: CodeGraphNode) => removeNode(node.id);
  const count = graph ? nodeCount(graph) : 0;
  const notes = graph ? truncationNotes(graph) : [];
  const drawn = roots.length > 0 && status !== 'loading' && status !== 'error' && !!graph?.indexed && count > 0;

  let main: React.ReactNode;
  if (roots.length === 0) {
    main = <GraphNotice>Grafiği görmek için önce bir proje klasörü açın.</GraphNotice>;
  } else if (status === 'loading') {
    main = <GraphNotice>Grafik hazırlanıyor…</GraphNotice>;
  } else if (status === 'error') {
    main = <GraphNotice role="alert">Grafik alınamadı: {error}</GraphNotice>;
  } else if (!graph) {
    main = (
      <GraphNotice>
        <p>Bir kavram, sembol ya da dosya adı yazıp arayın (ör. “payment”, “ToolBroker”).</p>
        <p>Ne yapabilirsiniz? Bir örneğe tıklayın, arama kutusu dolsun:</p>
        <GraphExamples />
      </GraphNotice>
    );
  } else if (!graph.indexed) {
    main = (
      <GraphNotice>
        <p>Bu çalışma alanı henüz indekslenmedi. Grafik kod indeksinden üretilir.</p>
        <button
          type="button"
          className="btn btn-primary"
          title="Açık klasörlerin kod indeksini oluşturur."
          onClick={buildIndexes}
        >
          İndeksle
        </button>
      </GraphNotice>
    );
  } else if (count === 0) {
    main = (
      <GraphNotice>
        “{graph.query}” ile eşleşen sembol ya da dosya yok. Kodda geçen adı deneyin (ör. kavramın İngilizce adı).
      </GraphNotice>
    );
  } else {
    main = (
      <GraphCanvas
        graph={graph}
        showRoots={showRoots}
        wheelZoom
        expandingId={expandingId}
        onOpenNode={openNode}
        onExpandNode={onExpand}
        onRemoveNode={onRemove}
        exhaustedIds={exhausted}
        selecting={asking}
        className="cg-canvas-main"
        highlight={asking ? highlight : null}
        selectedId={asking ? selectedId : null}
      />
    );
  }

  return (
    <div
      className="modal-backdrop"
      role="presentation"
      onClick={(e) => {
        if (e.target === e.currentTarget) closeView();
      }}
    >
      <div className="cg-dialog" role="dialog" aria-modal="true" aria-label="Kod Grafiği">
        <CodeGraphHeader />

        {drawn && graph && (
          <div className="cg-summary" role="status">
            <span>
              “{graph.query}”: {count} dosya · {graph.layers.length} katman · {graph.edges.length} bağlantı
            </span>
            <button
              type="button"
              className="cg-link-btn"
              title={HELP.undo}
              disabled={undoStack.length === 0}
              onClick={undo}
            >
              <Undo2 size={11} aria-hidden="true" /> Geri al
            </button>
            <button
              type="button"
              className="cg-link-btn"
              title={HELP.reset}
              disabled={!baseGraph || baseGraph === graph}
              onClick={resetGraph}
            >
              <RotateCcw size={11} aria-hidden="true" /> Grafiği temizle
            </button>
            {notice && <span className="cg-notice-line">{notice}</span>}
            {graph.unindexedRoots.length > 0 && (
              <span className="cg-warning">İndekslenmemiş kökler grafikte yok: {graph.unindexedRoots.join(', ')}</span>
            )}
            {notes.map((note) => (
              <span key={note} className="cg-warning">
                {note}
              </span>
            ))}
            {status === 'ready' && error && <span className="cg-warning">Genişletilemedi: {error}</span>}
          </div>
        )}

        {guideOpen && <GraphGuide />}

        <div className="cg-body">
          {main}
          {roots.length > 0 && asking && <GraphAskPanel onBuildIndexes={buildIndexes} />}
          {drawn && graph && !asking && (
            <aside className="cg-side" aria-label="Liste görünümü" title={HELP.list}>
              <GraphLayerList
                graph={graph}
                showRoots={showRoots}
                defaultOpen
                onOpenNode={openNode}
                onExpandNode={onExpand}
                onRemoveNode={onRemove}
                exhaustedIds={exhausted}
              />
            </aside>
          )}
        </div>
        <GraphLegend />
      </div>
    </div>
  );
};

export default CodeGraphView;
