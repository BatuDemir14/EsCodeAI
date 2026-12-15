import React from 'react';
import { describeNode, edgeKindName, layerName, nodeTitle } from '../graphData';
import { fitLabel, NODE_HEIGHT, NODE_WIDTH, type GraphLayout, type PlacedNode } from '../layout';
import { highlightEdgeKey, type GraphHighlight } from '../ask/answerView';
import { HELP } from '../help';
import type { CodeGraphNode } from '../types';

export interface GraphSceneProps {
  layout: GraphLayout;
  /** Marker id of the arrow head, unique per canvas. */
  arrowId: string;
  /** The node under the pointer or with keyboard focus: its edges and neighbours are emphasised. */
  activeId: string | null;
  showRoots: boolean;
  expandingId: string | null;
  /** Files and edges an answer refers to; null when no answer is shown. */
  highlight?: GraphHighlight | null;
  selectedId?: string | null;
  onActivate: (id: string | null) => void;
  onOpen: (node: CodeGraphNode) => void;
  onExpand?: (node: CodeGraphNode) => void;
  /** Omit to hide the "remove from graph" control (the chat card). */
  onRemove?: (node: CodeGraphNode) => void;
  /** A click picks the file for a question instead of opening it. */
  selecting?: boolean;
  /** Files whose "+" found nothing new: their "+" is shown as done. */
  exhaustedIds?: ReadonlySet<string>;
}

const EXPAND_SIZE = 16;

/** A small square button on a node ("+" adds its neighbours, "×" removes it). */
function NodeAction(props: {
  className: string;
  x: number;
  label: string;
  help: string;
  path: string;
  busy?: boolean;
  done?: boolean;
  onAct: () => void;
}) {
  const { className, x, label, help, path, busy, done, onAct } = props;
  return (
    <g
      className={`cg-node-action ${className}${done ? ' is-exhausted' : ''}`}
      transform={`translate(${x} 4)`}
      role="button"
      tabIndex={0}
      aria-label={label}
      aria-busy={busy}
      aria-disabled={done || undefined}
      onClick={(e) => {
        e.stopPropagation();
        onAct();
      }}
      onKeyDown={(e) => {
        if (e.key === 'Enter' || e.key === ' ') {
          e.preventDefault();
          e.stopPropagation();
          onAct();
        }
      }}
    >
      <title>{help}</title>
      <rect width={EXPAND_SIZE} height={EXPAND_SIZE} rx={4} />
      <path d={path} />
    </g>
  );
}

function GraphNodeBox({ placed, props, dimmed }: { placed: PlacedNode; props: GraphSceneProps; dimmed: boolean }) {
  const { node, layer } = placed;
  const { onOpen, onExpand, onRemove, onActivate, showRoots, expandingId, highlight, selectedId, selecting } = props;
  const exhausted = props.exhaustedIds?.has(node.id) ?? false;
  const marks = `${highlight?.nodes.has(node.id) ? ' is-highlight' : ''}${selectedId === node.id ? ' is-selected' : ''}`;
  const location = `${showRoots ? `${node.root}:` : ''}${node.path}`;
  const asked = `${highlight?.nodes.has(node.id) ? ', yanıtta geçiyor' : ''}${selectedId === node.id ? ', soru için seçili' : ''}`;
  const label = `${describeNode(node, layer)}${node.seed ? ', sorguyla eşleşti' : ''}${asked}. Enter: ${selecting ? 'soru için seç' : 'dosyayı aç'}${onExpand ? ', E: komşuları genişlet' : ''}${onRemove ? ', Delete: grafikten çıkar' : ''}`;
  const actions = (onExpand ? 1 : 0) + (onRemove ? 1 : 0);

  return (
    <g
      className={`cg-node${node.seed ? ' is-seed' : ''}${dimmed ? ' is-dim' : ''}${marks}`}
      transform={`translate(${placed.x} ${placed.y})`}
      role="button"
      tabIndex={0}
      aria-label={label}
      data-node-id={node.id}
      onClick={() => onOpen(node)}
      onKeyDown={(e) => {
        if (e.target !== e.currentTarget) return;
        if (e.key === 'Enter' || e.key === ' ') {
          e.preventDefault();
          onOpen(node);
        } else if (onExpand && (e.key === 'e' || e.key === 'E')) {
          e.preventDefault();
          onExpand(node);
        } else if (onRemove && (e.key === 'Delete' || e.key === 'Backspace')) {
          e.preventDefault();
          onRemove(node);
        }
      }}
      onFocus={() => onActivate(node.id)}
      onBlur={() => onActivate(null)}
      onMouseEnter={() => onActivate(node.id)}
      onMouseLeave={() => onActivate(null)}
    >
      <title>{`${node.symbol ? `${node.kind} ${node.symbol}\n` : ''}${location}:${node.line}\nKatman: ${layerName(layer)} (tahmin: ${node.layerRule})\n${selecting ? HELP.nodeSelect : HELP.nodeOpen}${onExpand ? ' “+”: komşularını ekler.' : ''}${onRemove ? ' “×”: grafikten çıkarır.' : ''}`}</title>
      <rect className="cg-node-box" width={NODE_WIDTH} height={NODE_HEIGHT} rx={6} />
      <text className="cg-node-title" x={9} y={15}>
        {fitLabel(nodeTitle(node), 25 - actions * 3)}
      </text>
      <text className="cg-node-path" x={9} y={29}>
        {fitLabel(location, 31, true)}
      </text>
      {onExpand && (
        <NodeAction
          className="cg-node-expand"
          x={NODE_WIDTH - EXPAND_SIZE - 5}
          label={
            exhausted ? `${nodeTitle(node)}: tüm komşular zaten grafikte` : `${nodeTitle(node)} komşularını genişlet`
          }
          help={exhausted ? HELP.expandDone : `Komşuları genişlet: ${HELP.expand}`}
          done={exhausted}
          path={`M 4 ${EXPAND_SIZE / 2} H ${EXPAND_SIZE - 4} M ${EXPAND_SIZE / 2} 4 V ${EXPAND_SIZE - 4}`}
          busy={expandingId === node.id}
          onAct={() => onExpand(node)}
        />
      )}
      {onRemove && (
        <NodeAction
          className="cg-node-remove"
          x={NODE_WIDTH - (EXPAND_SIZE + 5) * actions}
          label={`${nodeTitle(node)} grafikten çıkar`}
          help={`Grafikten çıkar: ${HELP.remove}`}
          path={`M 5 5 L ${EXPAND_SIZE - 5} ${EXPAND_SIZE - 5} M ${EXPAND_SIZE - 5} 5 L 5 ${EXPAND_SIZE - 5}`}
          onAct={() => onRemove(node)}
        />
      )}
    </g>
  );
}

/**
 * The drawing itself: layer bands, edges and file boxes. Memoised, so panning and zooming (a transform on
 * the parent) do not re-render it.
 */
export const GraphScene = React.memo(function GraphScene(props: GraphSceneProps) {
  const { layout, activeId, arrowId, highlight } = props;
  const neighbours = new Set<string>();
  if (activeId) {
    neighbours.add(activeId);
    for (const { edge } of layout.edges) {
      if (edge.from === activeId) neighbours.add(edge.to);
      if (edge.to === activeId) neighbours.add(edge.from);
    }
  }

  return (
    <>
      {layout.bands.map((band) => (
        <g key={band.layer.id} className="cg-band" data-layer={band.layer.id} aria-hidden="true">
          <rect x={band.x} y={band.y} width={band.width} height={band.height} rx={10} />
          <text x={band.x + 12} y={band.y + 20}>
            {layerName(band.layer)} · {band.layer.nodes.length}
          </text>
        </g>
      ))}
      <g aria-hidden="true">
        {layout.edges.map(({ edge, path }) => {
          const active = activeId !== null && (edge.from === activeId || edge.to === activeId);
          const lit = highlight?.edges.has(highlightEdgeKey(edge.from, edge.to)) ?? false;
          const dim = (activeId !== null && !active) || (highlight && !lit && !active);
          return (
            <path
              key={`${edge.from}|${edge.to}|${edge.kind}`}
              className={`cg-edge cg-edge-${edge.kind}${edge.crossRoot ? ' is-cross-root' : ''}${active ? ' is-active' : ''}${lit ? ' is-highlight' : ''}${dim ? ' is-dim' : ''}`}
              d={path}
              markerEnd={`url(#${arrowId})`}
            >
              <title>{`${edgeKindName(edge.kind)}: ${edge.target}${edge.crossRoot ? ' (kökler arası)' : ''}`}</title>
            </path>
          );
        })}
      </g>
      {layout.nodes.map((placed) => (
        <GraphNodeBox
          key={placed.node.id}
          placed={placed}
          props={props}
          dimmed={
            activeId !== null
              ? !neighbours.has(placed.node.id)
              : highlight != null && !highlight.nodes.has(placed.node.id)
          }
        />
      ))}
    </>
  );
});
