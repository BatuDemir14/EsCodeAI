import { create } from 'zustand';
import { indexApi } from '../../services/indexApi';
import { errorMessage } from '../../shared/helpers/errors';
import { readJson, writeJson } from '../../shared/helpers/storage';
import { isMultiRoot } from '../explorer/roots';
import { useWorkspaceStore, workspaceRoots } from '../explorer/store';
import { useEditorStore } from '../editor/store';
import { allNodes, mergeGraphs, nodeCount, nodeTitle } from './graphData';
import { recordAdded, removeFromGraph, type AddedBy } from './graphEdit';
import type { CodeGraph, CodeGraphDirection, CodeGraphNode, CodeGraphTarget } from './types';

/** The graph view asks for at most this many files; the backend's own limit is 300. */
export const VIEW_MAX_NODES = 150;

/** Set once the first-use guide was shown, so it opens by itself only the first time. */
export const GUIDE_SEEN_KEY = 'escode.codeGraph.guideSeen.v1';
/** Steps "Geri al" can go back. */
const MAX_UNDO = 30;

interface GraphSnapshot {
  graph: CodeGraph;
  addedBy: AddedBy;
}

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
  /** The search result before any "+" or "×": what "Grafiği temizle" returns to. */
  baseGraph: CodeGraph | null;
  /** For each file added with "+", the file it was expanded from. */
  addedBy: AddedBy;
  /** Earlier states for "Geri al", newest last. */
  undoStack: GraphSnapshot[];
  /** The "Nasıl kullanılır" guide is on screen. */
  guideOpen: boolean;
  /** What the last "+" did, in words ("Yeni bağlantı yok…", "3 dosya eklendi"). */
  notice: string | null;
  /** Files whose "+" found nothing new: every neighbour is already on screen. */
  exhaustedIds: string[];

  /** Opens the view; with a graph (from a chat card) it shows that one, with a query it searches. */
  openView: (initial?: { query?: string; graph?: CodeGraph }) => void;
  closeView: () => void;
  setQuery: (query: string) => void;
  setDepth: (depth: number) => void;
  setDirection: (direction: CodeGraphDirection) => void;
  search: () => Promise<void>;
  /** Adds the direct neighbours of one node to the graph on screen. */
  expand: (nodeId: string) => Promise<void>;
  /** Takes a file (and what was only added through it) out of the graph on screen; the code is not touched. */
  removeNode: (nodeId: string) => void;
  /** Goes back one "+" or "×". */
  undo: () => void;
  /** Back to the search result. */
  resetGraph: () => void;
  setGuideOpen: (open: boolean) => void;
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
  baseGraph: null,
  addedBy: {},
  undoStack: [],
  guideOpen: false,
  notice: null,
  exhaustedIds: [],

  openView: (initial) => {
    if (initial?.graph) {
      requestSeq++;
      set({
        isOpen: true,
        graph: initial.graph,
        query: initial.graph.query,
        status: 'ready',
        error: null,
        ...fresh(initial.graph)
      });
      return;
    }
    const firstTime = !readJson<boolean>(GUIDE_SEEN_KEY, false);
    if (firstTime) writeJson(GUIDE_SEEN_KEY, true);
    set({ isOpen: true, ...(firstTime ? { guideOpen: true } : {}) });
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
      if (seq === requestSeq) set({ graph, status: 'ready', ...fresh(graph) });
    } catch (err: unknown) {
      if (seq === requestSeq) set({ status: 'error', error: errorMessage(err) });
    }
  },

  expand: async (nodeId) => {
    const target = currentGraphTarget();
    const base = get().graph;
    if (!target || !base || get().expandingId) return;
    const title = (id: string) => {
      const node = allNodes(base).find((n) => n.id === id);
      return node ? nodeTitle(node) : id;
    };
    if (get().exhaustedIds.includes(nodeId)) {
      set({ notice: `Yeni bağlantı yok: ${title(nodeId)} için tüm komşular zaten grafikte.` });
      return;
    }

    const seq = requestSeq;
    set({ expandingId: nodeId, error: null });
    try {
      const neighbours = await indexApi.graph(target, { nodeId, depth: 1, maxNodes: 40, direction: get().direction });
      if (seq === requestSeq && get().graph === base) {
        const graph = mergeGraphs(base, neighbours);
        const files = nodeCount(graph) - nodeCount(base);
        const links = graph.edges.length - base.edges.length;
        if (files === 0 && links === 0) {
          set((s) => ({
            notice: `Yeni bağlantı yok: ${title(nodeId)} için tüm komşular zaten grafikte.`,
            exhaustedIds: [...s.exhaustedIds, nodeId]
          }));
        } else {
          set((s) => ({
            graph,
            notice: `${title(nodeId)}: ${files} dosya, ${links} bağlantı eklendi.`,
            addedBy: recordAdded(base, graph, nodeId, s.addedBy),
            undoStack: [...s.undoStack, { graph: base, addedBy: s.addedBy }].slice(-MAX_UNDO)
          }));
        }
      }
    } catch (err: unknown) {
      set({ error: errorMessage(err) });
    } finally {
      set({ expandingId: null });
    }
  },

  removeNode: (nodeId) => {
    const { graph, addedBy } = get();
    if (!graph) return;
    const next = removeFromGraph(graph, nodeId, addedBy);
    set((s) => ({
      ...next,
      undoStack: [...s.undoStack, { graph, addedBy }].slice(-MAX_UNDO),
      notice: null,
      exhaustedIds: []
    }));
  },
  undo: () => {
    const stack = get().undoStack;
    const last = stack[stack.length - 1];
    if (last) {
      set({ graph: last.graph, addedBy: last.addedBy, undoStack: stack.slice(0, -1), notice: null, exhaustedIds: [] });
    }
  },
  resetGraph: () => {
    const base = get().baseGraph;
    if (base) set({ graph: base, ...fresh(base) });
  },
  setGuideOpen: (guideOpen) => set({ guideOpen })
}));

/** A new search result: nothing added, nothing to undo. */
function fresh(
  graph: CodeGraph
): Pick<CodeGraphState, 'baseGraph' | 'addedBy' | 'undoStack' | 'notice' | 'exhaustedIds'> {
  return { baseGraph: graph, addedBy: {}, undoStack: [], notice: null, exhaustedIds: [] };
}
