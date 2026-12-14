import React, { useEffect } from 'react';
import { Search, Waypoints, X } from 'lucide-react';
import { useCodeIndexStore } from '../../codeIndex/store';
import { useWorkspaceRoots } from '../../explorer/store';
import { nodeCount, truncationNotes } from '../graphData';
import { openGraphNode, useCodeGraphStore } from '../store';
import type { CodeGraphDirection, CodeGraphNode } from '../types';
import GraphCanvas from './GraphCanvas';
import { GraphLayerList } from './GraphLayerList';
import { GraphLegend } from './GraphLegend';

const DIRECTIONS: { value: CodeGraphDirection; label: string }[] = [
  { value: 'both', label: 'İki yön' },
  { value: 'dependencies', label: 'Yalnızca kullandıkları' },
  { value: 'dependents', label: 'Yalnızca kullananlar' }
];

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
 * kept, so the view shows it again when reopened.
 */
const CodeGraphView: React.FC = () => {
  const roots = useWorkspaceRoots();
  const { query, depth, direction, graph, status, error, expandingId } = useCodeGraphStore();
  const { closeView, setQuery, setDepth, setDirection, search, expand } = useCodeGraphStore.getState();
  const showRoots = roots.length > 1;

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') closeView();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [closeView]);

  const openNode = (node: CodeGraphNode) => {
    openGraphNode(node);
    closeView();
  };
  const buildIndexes = () => {
    const index = useCodeIndexStore.getState();
    for (const root of roots) void index.build(root.path, false);
  };
  const count = graph ? nodeCount(graph) : 0;
  const notes = graph ? truncationNotes(graph) : [];

  let body: React.ReactNode;
  if (roots.length === 0) {
    body = <GraphNotice>Grafiği görmek için önce bir proje klasörü açın.</GraphNotice>;
  } else if (status === 'loading') {
    body = <GraphNotice>Grafik hazırlanıyor…</GraphNotice>;
  } else if (status === 'error') {
    body = <GraphNotice role="alert">Grafik alınamadı: {error}</GraphNotice>;
  } else if (!graph) {
    body = <GraphNotice>Bir kavram, sembol ya da dosya adı yazıp arayın (ör. “payment”, “ToolBroker”).</GraphNotice>;
  } else if (!graph.indexed) {
    body = (
      <GraphNotice>
        <p>Bu çalışma alanı henüz indekslenmedi. Grafik kod indeksinden üretilir.</p>
        <button type="button" className="btn btn-primary" onClick={buildIndexes}>
          İndeksle
        </button>
      </GraphNotice>
    );
  } else if (count === 0) {
    body = (
      <GraphNotice>
        “{graph.query}” ile eşleşen sembol ya da dosya yok. Kodda geçen adı deneyin (ör. kavramın İngilizce adı).
      </GraphNotice>
    );
  } else {
    body = (
      <div className="cg-body">
        <GraphCanvas
          graph={graph}
          showRoots={showRoots}
          wheelZoom
          expandingId={expandingId}
          onOpenNode={openNode}
          onExpandNode={(node) => void expand(node.id)}
          className="cg-canvas-main"
        />
        <aside className="cg-side" aria-label="Liste görünümü">
          <GraphLayerList
            graph={graph}
            showRoots={showRoots}
            defaultOpen
            onOpenNode={openNode}
            onExpandNode={(node) => void expand(node.id)}
          />
        </aside>
      </div>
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
        <header className="cg-header">
          <h2>
            <Waypoints size={16} aria-hidden="true" /> Kod Grafiği
          </h2>
          <form
            className="cg-search"
            role="search"
            onSubmit={(e) => {
              e.preventDefault();
              void search();
            }}
          >
            <input
              className="input-field"
              autoFocus
              aria-label="Kavram, sembol ya da dosya adı"
              placeholder="Kavram ya da sembol (ör. payment, ToolBroker)"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
            />
            <label>
              Derinlik
              <select className="input-field" value={depth} onChange={(e) => setDepth(Number(e.target.value))}>
                {[1, 2, 3, 4].map((d) => (
                  <option key={d} value={d}>
                    {d}
                  </option>
                ))}
              </select>
            </label>
            <label>
              Yön
              <select
                className="input-field"
                value={direction}
                onChange={(e) => setDirection(e.target.value as CodeGraphDirection)}
              >
                {DIRECTIONS.map((d) => (
                  <option key={d.value} value={d.value}>
                    {d.label}
                  </option>
                ))}
              </select>
            </label>
            <button type="submit" className="btn btn-primary" disabled={!query.trim() || status === 'loading'}>
              <Search size={13} aria-hidden="true" /> Ara
            </button>
          </form>
          <button
            type="button"
            className="icon-btn"
            title="Kapat (Esc)"
            aria-label="Kod Grafiğini kapat"
            onClick={closeView}
          >
            <X size={16} />
          </button>
        </header>

        {graph && graph.indexed && count > 0 && status !== 'loading' && (
          <div className="cg-summary" role="status">
            <span>
              “{graph.query}”: {count} dosya · {graph.layers.length} katman · {graph.edges.length} bağlantı
            </span>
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

        {body}
        <GraphLegend />
      </div>
    </div>
  );
};

export default CodeGraphView;
