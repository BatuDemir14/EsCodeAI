import type { CodeGraph, CodeGraphEdge, CodeGraphLayer, CodeGraphNode } from './types';

/** Turkish names of the layers the backend infers; unknown ids fall back to the backend's label. */
const LAYER_NAMES: Record<string, string> = {
  ui: 'Arayüz (UI)',
  api: 'API',
  application: 'Uygulama (Application)',
  domain: 'Alan (Domain)',
  infrastructure: 'Altyapı (Infrastructure)',
  tests: 'Testler',
  other: 'Diğer'
};

const LAYER_ORDER = ['ui', 'api', 'application', 'domain', 'infrastructure', 'tests', 'other'];

const EDGE_KIND_NAMES: Record<string, string> = {
  imports: 'içe aktarır',
  calls: 'çağırır',
  references: 'kullanır',
  inherits: 'türetilir',
  implements: 'uygular'
};

export const EDGE_KINDS = ['imports', 'calls', 'references', 'inherits', 'implements'] as const;

export const layerName = (layer: Pick<CodeGraphLayer, 'id' | 'label'>): string => LAYER_NAMES[layer.id] ?? layer.label;

export const edgeKindName = (kind: string): string => EDGE_KIND_NAMES[kind] ?? kind;

export const allNodes = (graph: CodeGraph): CodeGraphNode[] => graph.layers.flatMap((l) => l.nodes);

export const nodeCount = (graph: CodeGraph): number => graph.layers.reduce((sum, l) => sum + l.nodes.length, 0);

/** What a node is called: its declaration, or the file name when it has none. */
export function nodeTitle(node: CodeGraphNode): string {
  return node.symbol ?? node.path.slice(node.path.lastIndexOf('/') + 1);
}

/** `kind name, layer, path:line` — the accessible name of a node. */
export function describeNode(node: CodeGraphNode, layer: Pick<CodeGraphLayer, 'id' | 'label'>): string {
  const what = node.symbol ? `${node.kind} ${node.symbol}` : 'dosya';
  return `${what}, ${layerName(layer)} katmanı, ${node.path}:${node.line}`;
}

/** The structured graph a `code_graph` tool call carries, or null when the text is not one. */
export function parseGraph(displayJson: string | null | undefined): CodeGraph | null {
  if (!displayJson) return null;
  try {
    const value: unknown = JSON.parse(displayJson);
    if (!value || typeof value !== 'object') return null;
    const graph = value as Partial<CodeGraph>;
    if (!Array.isArray(graph.layers) || !Array.isArray(graph.edges)) return null;
    if (!graph.layers.every((l) => l && typeof l.id === 'string' && Array.isArray(l.nodes))) return null;
    return {
      query: String(graph.query ?? ''),
      indexed: graph.indexed !== false,
      unindexedRoots: Array.isArray(graph.unindexedRoots) ? graph.unindexedRoots : [],
      layers: graph.layers,
      edges: graph.edges,
      truncated: { nodes: false, depth: false, seeds: false, ...graph.truncated },
      depth: Number(graph.depth ?? 0),
      maxNodes: Number(graph.maxNodes ?? 0),
      layersInferred: true
    };
  } catch {
    return null;
  }
}

const edgeKey = (e: CodeGraphEdge) => `${e.from}\n${e.to}\n${e.kind}`;

/**
 * Adds the neighbours found by expanding one node to a graph: new files join their layer (after the ones
 * already there), known files and edges are kept as they are.
 */
export function mergeGraphs(base: CodeGraph, addition: CodeGraph): CodeGraph {
  const known = new Set(allNodes(base).map((n) => n.id));
  const layers = new Map<string, CodeGraphLayer>(base.layers.map((l) => [l.id, { ...l, nodes: [...l.nodes] }]));
  const origin = allNodes(base).find((n) => n.id === addition.query);
  for (const layer of addition.layers) {
    for (const node of layer.nodes) {
      if (known.has(node.id)) continue;
      known.add(node.id);
      const target = layers.get(layer.id) ?? { id: layer.id, label: layer.label, nodes: [] };
      // Depth counts from the original starting points, not from the expanded node.
      target.nodes.push({ ...node, seed: false, depth: (origin?.depth ?? 0) + Math.max(1, node.depth) });
      layers.set(layer.id, target);
    }
  }

  const edges = new Map(base.edges.map((e) => [edgeKey(e), e]));
  for (const edge of addition.edges) {
    if (!edges.has(edgeKey(edge))) edges.set(edgeKey(edge), edge);
  }

  const order = (id: string) => (LAYER_ORDER.includes(id) ? LAYER_ORDER.indexOf(id) : LAYER_ORDER.length);
  return {
    ...base,
    layers: [...layers.values()].sort((a, b) => order(a.id) - order(b.id)),
    edges: [...edges.values()]
  };
}

/** Per node: the edges that leave it and the edges that reach it. */
export function relationsOf(graph: CodeGraph): Map<string, { uses: CodeGraphEdge[]; usedBy: CodeGraphEdge[] }> {
  const relations = new Map<string, { uses: CodeGraphEdge[]; usedBy: CodeGraphEdge[] }>();
  const of = (id: string) => {
    let entry = relations.get(id);
    if (!entry) relations.set(id, (entry = { uses: [], usedBy: [] }));
    return entry;
  };
  for (const edge of graph.edges) {
    of(edge.from).uses.push(edge);
    of(edge.to).usedBy.push(edge);
  }
  return relations;
}

/** The notes a truncated graph shows, in words. */
export function truncationNotes(graph: CodeGraph): string[] {
  const notes: string[] = [];
  if (graph.truncated.seeds) notes.push('Sorguyla eşleşen dosyaların yalnızca en iyi eşleşenleri başlangıç alındı.');
  if (graph.truncated.nodes)
    notes.push(`Düğüm sınırına (${graph.maxNodes}) ulaşıldı; bağlı bazı dosyalar gösterilmiyor.`);
  if (graph.truncated.depth) notes.push('Son seviyedeki dosyalar daha fazla genişletilmedi.');
  return notes;
}
