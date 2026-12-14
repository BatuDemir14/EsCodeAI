import React from 'react';
import { describeNode, edgeKindName, layerName, nodeTitle } from '../graphData';
import { fitLabel, NODE_HEIGHT, NODE_WIDTH, type GraphLayout, type PlacedNode } from '../layout';
import type { CodeGraphNode } from '../types';

export interface GraphSceneProps {
  layout: GraphLayout;
  /** Marker id of the arrow head, unique per canvas. */
  arrowId: string;
  /** The node under the pointer or with keyboard focus: its edges and neighbours are emphasised. */
  activeId: string | null;
  showRoots: boolean;
  expandingId: string | null;
  onActivate: (id: string | null) => void;
  onOpen: (node: CodeGraphNode) => void;
  onExpand?: (node: CodeGraphNode) => void;
}

const EXPAND_SIZE = 16;

function GraphNodeBox({ placed, props, dimmed }: { placed: PlacedNode; props: GraphSceneProps; dimmed: boolean }) {
  const { node, layer } = placed;
  const { onOpen, onExpand, onActivate, showRoots, expandingId } = props;
  const location = `${showRoots ? `${node.root}:` : ''}${node.path}`;
  const label = `${describeNode(node, layer)}${node.seed ? ', sorguyla eşleşti' : ''}. Enter: dosyayı aç${onExpand ? ', E: komşuları genişlet' : ''}`;

  return (
    <g
      className={`cg-node${node.seed ? ' is-seed' : ''}${dimmed ? ' is-dim' : ''}`}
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
        }
      }}
      onFocus={() => onActivate(node.id)}
      onBlur={() => onActivate(null)}
      onMouseEnter={() => onActivate(node.id)}
      onMouseLeave={() => onActivate(null)}
    >
      <title>{`${node.symbol ? `${node.kind} ${node.symbol}\n` : ''}${location}:${node.line}\nKatman: ${layerName(layer)} (tahmin: ${node.layerRule})`}</title>
      <rect className="cg-node-box" width={NODE_WIDTH} height={NODE_HEIGHT} rx={6} />
      <text className="cg-node-title" x={9} y={15}>
        {fitLabel(nodeTitle(node), onExpand ? 22 : 25)}
      </text>
      <text className="cg-node-path" x={9} y={29}>
        {fitLabel(location, 31, true)}
      </text>
      {onExpand && (
        <g
          className="cg-node-expand"
          transform={`translate(${NODE_WIDTH - EXPAND_SIZE - 5} 4)`}
          role="button"
          tabIndex={0}
          aria-label={`${nodeTitle(node)} komşularını genişlet`}
          aria-busy={expandingId === node.id}
          onClick={(e) => {
            e.stopPropagation();
            onExpand(node);
          }}
          onKeyDown={(e) => {
            if (e.key === 'Enter' || e.key === ' ') {
              e.preventDefault();
              e.stopPropagation();
              onExpand(node);
            }
          }}
        >
          <title>Komşuları genişlet</title>
          <rect width={EXPAND_SIZE} height={EXPAND_SIZE} rx={4} />
          <path d={`M 4 ${EXPAND_SIZE / 2} H ${EXPAND_SIZE - 4} M ${EXPAND_SIZE / 2} 4 V ${EXPAND_SIZE - 4}`} />
        </g>
      )}
    </g>
  );
}

/**
 * The drawing itself: layer bands, edges and file boxes. Memoised, so panning and zooming (a transform on
 * the parent) do not re-render it.
 */
export const GraphScene = React.memo(function GraphScene(props: GraphSceneProps) {
  const { layout, activeId, arrowId } = props;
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
          return (
            <path
              key={`${edge.from}|${edge.to}|${edge.kind}`}
              className={`cg-edge cg-edge-${edge.kind}${edge.crossRoot ? ' is-cross-root' : ''}${active ? ' is-active' : ''}${activeId && !active ? ' is-dim' : ''}`}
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
          dimmed={activeId !== null && !neighbours.has(placed.node.id)}
        />
      ))}
    </>
  );
});
