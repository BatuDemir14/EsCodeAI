import { create } from 'zustand';
import { indexApi } from '../../services/indexApi';
import { errorMessage } from '../../shared/helpers/errors';
import { isMultiRoot } from '../explorer/roots';
import { useWorkspaceStore, workspaceRoots } from '../explorer/store';
import { useEditorStore } from '../editor/store';
import { mergeGraphs } from './graphData';
import type { CodeGraph, CodeGraphDirection, CodeGraphNode, CodeGraphTarget } from './types';

/** The graph view asks for at most this many files; the backend's own limit is 300. */
export const VIEW_MAX_NODES = 150;

export type CodeGraphStatus = 'idle' | 'loading' | 'ready' | 'error';

export interface CodeGraphState {
  /** The "Kod Grafiği" view is on screen. Its graph survives closing, so reopening shows it again. */
  isOpen: boolean;
  query: string;
  depth: number;
  direction: CodeGraphDirection;
  graph: CodeGraph | null;
  status: CodeGraphStatus;
  error: string | null;
  /** Node whose neighbours are being loaded. */
  expandingId: string | null;

  /** Opens the view; with a graph (from a chat card) it shows that one, with a query it searches. */
  openView: (initial?: { query?: string; graph?: CodeGraph }) => void;
  closeView: () => void;
  setQuery: (query: string) => void;
  setDepth: (depth: number) => void;
  setDirection: (direction: CodeGraphDirection) => void;
  search: () => Promise<void>;
  /** Adds the direct neighbours of one node to the graph on screen. */
  expand: (nodeId: string) => Promise<void>;
}

/** The stored workspace when several roots are open (one graph over all of them), else the single folder. */
export function currentGraphTarget(): CodeGraphTarget | null {
  const { workspaceId, workspacePath } = useWorkspaceStore.getState();
  const roots = workspaceRoots();
  if (workspaceId && isMultiRoot(roots)) return { workspaceId };
  return workspacePath ? { workspacePath } : null;
}

/** Opens the file of a node at its line: `root:path` with several roots, the plain path with one. */
export function openGraphNode(node: Pick<CodeGraphNode, 'id' | 'path' | 'line'>): void {
  const address = isMultiRoot(workspaceRoots()) ? node.id : node.path;
  void useEditorStore.getState().openFile(address, node.line);
}

let requestSeq = 0;

export const useCodeGraphStore = create<CodeGraphState>((set, get) => ({
  isOpen: false,
  query: '',
  depth: 2,
  direction: 'both',
  graph: null,
  status: 'idle',
  error: null,
  expandingId: null,

  openView: (initial) => {
    if (initial?.graph) {
      requestSeq++;
      set({ isOpen: true, graph: initial.graph, query: initial.graph.query, status: 'ready', error: null });
      return;
    }
    set({ isOpen: true });
    if (initial?.query) {
      set({ query: initial.query });
      void get().search();
    }
  },
  closeView: () => set({ isOpen: false }),
  setQuery: (query) => set({ query }),
  setDepth: (depth) => set({ depth }),
  setDirection: (direction) => set({ direction }),

  search: async () => {
    const { query, depth, direction } = get();
    const target = currentGraphTarget();
    const text = query.trim();
    if (!target || !text) return;

    const seq = ++requestSeq;
    set({ status: 'loading', error: null });
    try {
      const graph = await indexApi.graph(target, { query: text, depth, direction, maxNodes: VIEW_MAX_NODES });
      // A newer search (or a graph opened from the chat) wins over a slow older answer.
      if (seq === requestSeq) set({ graph, status: 'ready' });
    } catch (err: unknown) {
      if (seq === requestSeq) set({ status: 'error', error: errorMessage(err) });
    }
  },

  expand: async (nodeId) => {
    const target = currentGraphTarget();
    const base = get().graph;
    if (!target || !base || get().expandingId) return;

    const seq = requestSeq;
    set({ expandingId: nodeId, error: null });
    try {
      const neighbours = await indexApi.graph(target, { nodeId, depth: 1, maxNodes: 40, direction: get().direction });
      if (seq === requestSeq && get().graph === base) set({ graph: mergeGraphs(base, neighbours) });
    } catch (err: unknown) {
      set({ error: errorMessage(err) });
    } finally {
      set({ expandingId: null });
    }
  }
}));
