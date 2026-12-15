import { allNodes } from './graphData';
import type { CodeGraph } from './types';

/** For each file added with "+", the file whose expansion added it. */
export type AddedBy = Readonly<Record<string, string>>;

/** The files a merge added to `before`, each recorded as added by `expandedId`. */
export function recordAdded(before: CodeGraph, after: CodeGraph, expandedId: string, addedBy: AddedBy): AddedBy {
  const known = new Set(allNodes(before).map((n) => n.id));
  const next: Record<string, string> = { ...addedBy };
  for (const node of allNodes(after)) {
    if (!known.has(node.id)) next[node.id] = expandedId;
  }
  return next;
}

/** True when `id` was added (directly or further down) through the expansion of `ancestor`. */
function addedThrough(id: string, ancestor: string, addedBy: AddedBy): boolean {
  const seen = new Set<string>();
  let current = addedBy[id];
  while (current && !seen.has(current)) {
    if (current === ancestor) return true;
    seen.add(current);
    current = addedBy[current];
  }
  return false;
}

/**
 * Takes a file out of the graph, like collapsing it in other graph tools: its edges go, and so does every file
 * that was added through its expansion, or that was added by any expansion and is no longer connected to a
 * starting point. Files of the search result itself stay unless removed one by one. Never touches the code.
 */
export function removeFromGraph(
  graph: CodeGraph,
  id: string,
  addedBy: AddedBy
): { graph: CodeGraph; addedBy: AddedBy } {
  const removed = new Set<string>([id]);
  for (const node of allNodes(graph)) {
    if (addedThrough(node.id, id, addedBy)) removed.add(node.id);
  }

  let edges = graph.edges.filter((e) => !removed.has(e.from) && !removed.has(e.to));
  const remaining = allNodes(graph).filter((n) => !removed.has(n.id));
  const seeds = remaining.filter((n) => n.seed).map((n) => n.id);
  if (seeds.length > 0) {
    const reached = new Set(seeds);
    const queue = [...seeds];
    while (queue.length > 0) {
      const at = queue.shift()!;
      for (const edge of edges) {
        const other = edge.from === at ? edge.to : edge.to === at ? edge.from : null;
        if (other && !reached.has(other)) {
          reached.add(other);
          queue.push(other);
        }
      }
    }
    for (const node of remaining) {
      if (addedBy[node.id] && !reached.has(node.id)) removed.add(node.id);
    }
    edges = edges.filter((e) => !removed.has(e.from) && !removed.has(e.to));
  }

  const nextAddedBy: Record<string, string> = {};
  for (const [node, parent] of Object.entries(addedBy)) {
    if (!removed.has(node)) nextAddedBy[node] = parent;
  }
  const layers = graph.layers
    .map((l) => ({ ...l, nodes: l.nodes.filter((n) => !removed.has(n.id)) }))
    .filter((l) => l.nodes.length > 0);
  return { graph: { ...graph, layers, edges }, addedBy: nextAddedBy };
}
