import React, { lazy, Suspense } from 'react';
import { Maximize2, Waypoints } from 'lucide-react';
import { useWorkspaceRoots } from '../../explorer/store';
import { layerName, nodeCount, truncationNotes } from '../graphData';
import { openGraphNode, useCodeGraphStore } from '../store';
import type { CodeGraph } from '../types';
import { GraphLayerList } from './GraphLayerList';

// The drawing is loaded only when a graph card is on screen; the chat itself stays small.
const GraphCanvas = lazy(() => import('./GraphCanvas'));

/**
 * A `code_graph` result in the chat: the layers with their file counts, a small interactive drawing, the
 * same content as a collapsible list, and a button that opens it in the full "Kod Grafiği" view.
 */
export const CodeGraphCard: React.FC<{ graph: CodeGraph }> = ({ graph }) => {
  const showRoots = useWorkspaceRoots().length > 1;
  const count = nodeCount(graph);
  const notes = truncationNotes(graph);
  if (count === 0) return null;

  return (
    <section className="cg-card" aria-label={`Kod grafiği: ${graph.query}`}>
      <header className="cg-card-header">
        <span className="cg-card-title">
          <Waypoints size={13} aria-hidden="true" /> Kod grafiği: “{graph.query}”
        </span>
        <span className="cg-card-counts">
          {count} dosya · {graph.layers.length} katman · {graph.edges.length} bağlantı
        </span>
        <button
          type="button"
          className="btn cg-card-open"
          onClick={() => useCodeGraphStore.getState().openView({ graph })}
          aria-label="Grafik görünümünde aç"
        >
          <Maximize2 size={12} aria-hidden="true" /> Grafik görünümünde aç
        </button>
      </header>

      <ul className="cg-card-layers" aria-label="Katmanlar">
        {graph.layers.map((layer) => (
          <li key={layer.id} className="chip" data-layer={layer.id}>
            {layerName(layer)} <strong>{layer.nodes.length}</strong>
          </li>
        ))}
      </ul>

      <Suspense fallback={<div className="cg-card-canvas cg-notice">Grafik yükleniyor…</div>}>
        <GraphCanvas graph={graph} showRoots={showRoots} onOpenNode={openGraphNode} className="cg-card-canvas" />
      </Suspense>

      <p className="cg-inferred-note" role="note">
        Katmanlar proje ve klasör adlarından <strong>tahmin edilir</strong>; bağlantılar ad eşleşmesidir. Yakınlaştırmak
        için Ctrl/⌘ + tekerlek ya da düğmeler.
      </p>
      {notes.map((note) => (
        <p key={note} className="cg-warning">
          {note}
        </p>
      ))}

      <details className="cg-card-list">
        <summary>Liste olarak göster (katmanlara göre)</summary>
        <GraphLayerList graph={graph} showRoots={showRoots} defaultOpen={false} onOpenNode={openGraphNode} />
      </details>
    </section>
  );
};
