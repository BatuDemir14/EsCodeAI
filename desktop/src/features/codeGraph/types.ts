/** A file of the code graph. `id` is `rootName:path`; `symbol` is the declaration the file stands for. */
export interface CodeGraphNode {
  id: string;
  root: string;
  path: string;
  symbol: string | null;
  kind: string;
  line: number;
  /** Distance from the starting points of the query (0 for a starting point). */
  depth: number;
  seed: boolean;
  /** The naming rule that put the file in its layer, e.g. `project *.Api`. */
  layerRule: string;
}

export type CodeGraphEdgeKind = 'imports' | 'calls' | 'references' | 'inherits' | 'implements';

/** `from` uses `to`. `target` is the name or import specifier that links them. */
export interface CodeGraphEdge {
  from: string;
  to: string;
  kind: CodeGraphEdgeKind | string;
  /** The edge joins two workspace roots. */
  crossRoot: boolean;
  target: string;
  line: number;
}

export interface CodeGraphLayer {
  id: string;
  label: string;
  nodes: CodeGraphNode[];
}

export interface CodeGraphTruncation {
  nodes: boolean;
  depth: boolean;
  seeds: boolean;
}

/** A layered sub-graph of the workspace's code index. Layers are inferred from names; edges are name matches. */
export interface CodeGraph {
  query: string;
  indexed: boolean;
  unindexedRoots: string[];
  layers: CodeGraphLayer[];
  edges: CodeGraphEdge[];
  truncated: CodeGraphTruncation;
  depth: number;
  maxNodes: number;
  layersInferred: boolean;
}

export type CodeGraphDirection = 'both' | 'dependencies' | 'dependents';

export interface CodeGraphRequest {
  query?: string;
  nodeId?: string;
  depth?: number;
  maxNodes?: number;
  direction?: CodeGraphDirection;
}

/** Which indexes a graph request is about: a stored workspace (all its roots) or one folder. */
export type CodeGraphTarget = { workspaceId: string } | { workspacePath: string };
