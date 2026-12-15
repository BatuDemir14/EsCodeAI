import React, { useMemo } from 'react';
import { Plus, X } from 'lucide-react';
import { allNodes, describeNode, edgeKindName, layerName, nodeTitle, relationsOf } from '../graphData';
import { HELP } from '../help';
import type { CodeGraph, CodeGraphEdge, CodeGraphNode } from '../types';

export interface GraphLayerListProps {
  graph: CodeGraph;
  onOpenNode: (node: CodeGraphNode) => void;
  onExpandNode?: (node: CodeGraphNode) => void;
  onRemoveNode?: (node: CodeGraphNode) => void;
  /** Files whose "+" found nothing new. */
  exhaustedIds?: ReadonlySet<string>;
  showRoots: boolean;
  /** Layers start opened (the graph view) or closed (the chat card). */
  defaultOpen: boolean;
}

const MAX_RELATIONS = 6;

function relationText(
  edges: CodeGraphEdge[],
  other: (e: CodeGraphEdge) => string,
  titles: Map<string, string>
): string {
  const names = [...new Set(edges.map((e) => `${titles.get(other(e)) ?? other(e)} (${edgeKindName(e.kind)})`))];
  const shown = names.slice(0, MAX_RELATIONS).join(', ');
  return names.length > MAX_RELATIONS ? `${shown} ve ${names.length - MAX_RELATIONS} bağlantı daha` : shown;
}

/**
 * The graph as text: one collapsible group per layer, each file a button that opens it, with what it uses
 * and what uses it in words. The non-visual twin of the drawing; everything in the drawing is here too.
 */
export const GraphLayerList: React.FC<GraphLayerListProps> = ({
  graph,
  onOpenNode,
  onExpandNode,
  onRemoveNode,
  exhaustedIds,
  showRoots,
  defaultOpen
}) => {
  const relations = useMemo(() => relationsOf(graph), [graph]);
  const titles = useMemo(() => new Map(allNodes(graph).map((n) => [n.id, nodeTitle(n)])), [graph]);

  return (
    <div className="cg-list" role="group" aria-label="Katmanlara göre dosya listesi">
      {graph.layers.map((layer) => (
        <details key={layer.id} className="cg-list-layer" open={defaultOpen}>
          <summary>
            {layerName(layer)} <span className="cg-list-count">{layer.nodes.length} dosya</span>
          </summary>
          <ul>
            {layer.nodes.map((node) => {
              const relation = relations.get(node.id);
              return (
                <li key={node.id} className={node.seed ? 'is-seed' : undefined}>
                  <div className="cg-list-row">
                    <button
                      type="button"
                      className="cg-list-open"
                      title={`${HELP.nodeOpen} Katman tahmini: ${node.layerRule}`}
                      aria-label={`${describeNode(node, layer)} dosyasını aç`}
                      onClick={() => onOpenNode(node)}
                    >
                      <span className="cg-list-title">{nodeTitle(node)}</span>
                      <span className="cg-list-path">
                        {showRoots ? `${node.root}:` : ''}
                        {node.path}:{node.line}
                      </span>
                    </button>
                    {onExpandNode && (
                      <button
                        type="button"
                        className="icon-btn"
                        title={exhaustedIds?.has(node.id) ? HELP.expandDone : `Komşuları genişlet: ${HELP.expand}`}
                        aria-label={
                          exhaustedIds?.has(node.id)
                            ? `${nodeTitle(node)}: tüm komşular zaten grafikte`
                            : `${nodeTitle(node)} komşularını genişlet`
                        }
                        aria-disabled={exhaustedIds?.has(node.id) || undefined}
                        onClick={() => onExpandNode(node)}
                      >
                        <Plus size={12} />
                      </button>
                    )}
                    {onRemoveNode && (
                      <button
                        type="button"
                        className="icon-btn"
                        title={`Grafikten çıkar: ${HELP.remove}`}
                        aria-label={`${nodeTitle(node)} grafikten çıkar`}
                        onClick={() => onRemoveNode(node)}
                      >
                        <X size={12} />
                      </button>
                    )}
                  </div>
                  {relation && relation.uses.length > 0 && (
                    <div className="cg-list-relation">
                      Kullandığı: {relationText(relation.uses, (e) => e.to, titles)}
                    </div>
                  )}
                  {relation && relation.usedBy.length > 0 && (
                    <div className="cg-list-relation">
                      Kullanan: {relationText(relation.usedBy, (e) => e.from, titles)}
                    </div>
                  )}
                </li>
              );
            })}
          </ul>
        </details>
      ))}
    </div>
  );
};
