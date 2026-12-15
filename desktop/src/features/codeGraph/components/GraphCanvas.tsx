import React, { useCallback, useEffect, useId, useMemo, useRef, useState } from 'react';
import { Maximize, ZoomIn, ZoomOut } from 'lucide-react';
import { nodeCount } from '../graphData';
import { fitView, layoutGraph, zoomAt, type ViewTransform } from '../layout';
import type { GraphHighlight } from '../ask/answerView';
import { HELP } from '../help';
import type { CodeGraph, CodeGraphNode } from '../types';
import { GraphScene } from './GraphScene';

export interface GraphCanvasProps {
  graph: CodeGraph;
  onOpenNode: (node: CodeGraphNode) => void;
  /** Omit to hide the "expand neighbours" control (the chat card). */
  onExpandNode?: (node: CodeGraphNode) => void;
  /** Omit to hide the "remove from graph" control (the chat card). */
  onRemoveNode?: (node: CodeGraphNode) => void;
  /** A click on a file picks it for a question instead of opening it. */
  selecting?: boolean;
  /** Files whose "+" found nothing new. */
  exhaustedIds?: ReadonlySet<string>;
  expandingId?: string | null;
  showRoots: boolean;
  /** Zoom with the plain mouse wheel. Off inside scrolling content, where Ctrl/⌘ + wheel zooms instead. */
  wheelZoom?: boolean;
  className?: string;
  /** Files and edges an answer refers to: emphasised, the rest dimmed. */
  highlight?: GraphHighlight | null;
  /** The file picked as the focus of a question. */
  selectedId?: string | null;
}

const PAN_STEP = 60;
const ZOOM_STEP = 1.25;

/**
 * The graph as an SVG picture that can be dragged, zoomed and operated with the keyboard: Tab moves
 * through the files, Enter opens one, E expands its neighbours, the arrow keys pan, + and - zoom, 0 fits.
 */
const GraphCanvas: React.FC<GraphCanvasProps> = ({
  graph,
  onOpenNode,
  onExpandNode,
  onRemoveNode,
  selecting = false,
  exhaustedIds,
  expandingId = null,
  showRoots,
  wheelZoom = false,
  className,
  highlight = null,
  selectedId = null
}) => {
  const layout = useMemo(() => layoutGraph(graph), [graph]);
  const viewport = useRef<HTMLDivElement>(null);
  const drag = useRef<{ x: number; y: number } | null>(null);
  const [view, setView] = useState<ViewTransform>({ x: 16, y: 16, scale: 1 });
  const [activeId, setActiveId] = useState<string | null>(null);
  const arrowId = `cg-arrow-${useId().replace(/[^a-zA-Z0-9]/g, '')}`;

  const fit = useCallback(() => {
    const box = viewport.current;
    setView(fitView(layout, box?.clientWidth ?? 0, box?.clientHeight ?? 0));
  }, [layout]);

  // A new query starts fitted; expanding a node keeps the user's position.
  const fitRef = useRef(fit);
  fitRef.current = fit;
  useEffect(() => {
    fitRef.current();
  }, [graph.query]);

  const zoom = useCallback((factor: number, cx?: number, cy?: number) => {
    const box = viewport.current;
    setView((v) => zoomAt(v, factor, cx ?? (box?.clientWidth ?? 0) / 2, cy ?? (box?.clientHeight ?? 0) / 2));
  }, []);

  useEffect(() => {
    const box = viewport.current;
    if (!box) return;
    // Not a React handler: it has to be able to stop the page from scrolling.
    const onWheel = (e: WheelEvent) => {
      if (!wheelZoom && !e.ctrlKey && !e.metaKey) return;
      e.preventDefault();
      const rect = box.getBoundingClientRect();
      zoom(e.deltaY < 0 ? 1.12 : 1 / 1.12, e.clientX - rect.left, e.clientY - rect.top);
    };
    box.addEventListener('wheel', onWheel, { passive: false });
    return () => box.removeEventListener('wheel', onWheel);
  }, [wheelZoom, zoom]);

  const onKeyDown = (e: React.KeyboardEvent) => {
    const pan = (dx: number, dy: number) => setView((v) => ({ ...v, x: v.x + dx, y: v.y + dy }));
    if (e.key === 'ArrowLeft') pan(PAN_STEP, 0);
    else if (e.key === 'ArrowRight') pan(-PAN_STEP, 0);
    else if (e.key === 'ArrowUp') pan(0, PAN_STEP);
    else if (e.key === 'ArrowDown') pan(0, -PAN_STEP);
    else if (e.key === '+' || e.key === '=') zoom(ZOOM_STEP);
    else if (e.key === '-') zoom(1 / ZOOM_STEP);
    else if (e.key === '0') fit();
    else return;
    e.preventDefault();
  };

  return (
    <div className={`cg-canvas ${className ?? ''}`}>
      <div className="cg-zoom-bar" role="toolbar" aria-label="Grafik yakınlaştırma">
        <button
          type="button"
          className="icon-btn"
          title={HELP.zoomIn}
          aria-label="Yakınlaştır"
          onClick={() => zoom(ZOOM_STEP)}
        >
          <ZoomIn size={14} />
        </button>
        <button
          type="button"
          className="icon-btn"
          title={HELP.zoomOut}
          aria-label="Uzaklaştır"
          onClick={() => zoom(1 / ZOOM_STEP)}
        >
          <ZoomOut size={14} />
        </button>
        <button type="button" className="icon-btn" title={HELP.fit} aria-label="Tümünü sığdır" onClick={fit}>
          <Maximize size={14} />
        </button>
        <span className="cg-zoom-value" aria-live="polite">
          %{Math.round(view.scale * 100)}
        </span>
      </div>
      {/* A pannable region, like a scrollable one: focusable so the keyboard can move and zoom it. */}
      {/* eslint-disable jsx-a11y/no-noninteractive-element-interactions, jsx-a11y/no-noninteractive-tabindex */}
      <div
        ref={viewport}
        className="cg-viewport"
        role="group"
        tabIndex={0}
        aria-label={`Kod grafiği: ${nodeCount(graph)} dosya, ${graph.layers.length} katman, ${graph.edges.length} bağlantı. Ok tuşları kaydırır, artı ve eksi yakınlaştırır, 0 sığdırır; dosyalar Tab ile gezilir.`}
        onKeyDown={onKeyDown}
        onPointerDown={(e) => {
          if (e.button !== 0 || (e.target as Element).closest('.cg-node')) return;
          drag.current = { x: e.clientX - view.x, y: e.clientY - view.y };
          e.currentTarget.setPointerCapture?.(e.pointerId);
        }}
        onPointerMove={(e) => {
          const start = drag.current;
          if (start) setView((v) => ({ ...v, x: e.clientX - start.x, y: e.clientY - start.y }));
        }}
        onPointerUp={() => (drag.current = null)}
        onPointerCancel={() => (drag.current = null)}
      >
        {/* eslint-enable jsx-a11y/no-noninteractive-element-interactions, jsx-a11y/no-noninteractive-tabindex */}
        <svg className="cg-svg" width="100%" height="100%">
          <defs>
            <marker id={arrowId} viewBox="0 0 8 8" refX="7" refY="4" markerWidth="7" markerHeight="7" orient="auto">
              <path d="M 0 0 L 8 4 L 0 8 z" fill="context-stroke" />
            </marker>
          </defs>
          <g transform={`translate(${view.x} ${view.y}) scale(${view.scale})`}>
            <GraphScene
              layout={layout}
              arrowId={arrowId}
              activeId={activeId}
              showRoots={showRoots}
              expandingId={expandingId}
              highlight={highlight}
              selectedId={selectedId}
              onActivate={setActiveId}
              onOpen={onOpenNode}
              onExpand={onExpandNode}
              onRemove={onRemoveNode}
              selecting={selecting}
              exhaustedIds={exhaustedIds}
            />
          </g>
        </svg>
      </div>
    </div>
  );
};

export default GraphCanvas;
