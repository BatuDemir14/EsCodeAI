import { beforeEach, describe, expect, it, vi } from 'vitest';
import { indexApi } from '../../services/indexApi';
import { makeGraph, makeGraphEdge, makeGraphNode, makeWorkspace } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import { useWorkspaceStore } from '../explorer/store';
import { allNodes } from './graphData';
import { recordAdded, removeFromGraph } from './graphEdit';
import { mergeGraphs } from './graphData';
import { useCodeGraphStore } from './store';

const SERVICE = 'api:src/services/PaymentService.ts';
const REPOSITORY = 'api:src/repositories/PaymentRepository.ts';
const DB = 'api:src/db/Db.ts';
const POOL = 'api:src/db/Pool.ts';

const ids = (graph: ReturnType<typeof makeGraph>) =>
  allNodes(graph)
    .map((n) => n.id)
    .sort();

/** The repository expanded to Db, then Db expanded to Pool. */
function expandedTwice() {
  const base = makeGraph();
  const db = makeGraphNode(DB);
  const pool = makeGraphNode(POOL);
  const first = mergeGraphs(
    base,
    makeGraph({
      query: REPOSITORY,
      layers: [{ id: 'infrastructure', label: 'I', nodes: [db] }],
      edges: [makeGraphEdge(REPOSITORY, DB)]
    })
  );
  let addedBy = recordAdded(base, first, REPOSITORY, {});
  const second = mergeGraphs(
    first,
    makeGraph({
      query: DB,
      layers: [{ id: 'infrastructure', label: 'I', nodes: [pool] }],
      edges: [makeGraphEdge(DB, POOL)]
    })
  );
  addedBy = recordAdded(first, second, DB, addedBy);
  return { base, graph: second, addedBy };
}

describe('removeFromGraph', () => {
  it('collapses a file: its edges and everything added through it go', () => {
    const { base, graph, addedBy } = expandedTwice();
    expect(addedBy).toEqual({ [DB]: REPOSITORY, [POOL]: DB });

    const result = removeFromGraph(graph, DB, addedBy);

    expect(ids(result.graph)).toEqual(ids(base));
    expect(result.graph.edges.some((e) => e.from === DB || e.to === DB || e.to === POOL)).toBe(false);
    expect(result.addedBy).toEqual({});
  });

  it('drops added files left without a path to a starting point, but keeps the search result', () => {
    const { graph, addedBy } = expandedTwice();

    const result = removeFromGraph(graph, REPOSITORY, addedBy);

    expect(ids(result.graph)).not.toContain(DB);
    expect(ids(result.graph)).not.toContain(POOL);
    expect(ids(result.graph)).toContain(SERVICE);
    expect(ids(result.graph)).toContain('mobil:src/screens/CheckoutScreen.tsx');
    // An emptied layer disappears with its last file.
    expect(result.graph.layers.map((l) => l.id)).not.toContain('infrastructure');
  });
});

describe('code graph store: remove, undo, reset', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
    resetStores();
    const workspace = makeWorkspace(['api', 'mobil']);
    useWorkspaceStore.setState({
      workspaceId: workspace.id,
      roots: workspace.roots,
      workspacePath: workspace.roots[0].path
    });
  });

  it('undoes an expansion and a removal step by step, and resets to the search result', async () => {
    const base = makeGraph();
    vi.spyOn(indexApi, 'graph')
      .mockResolvedValueOnce(base)
      .mockResolvedValueOnce(
        makeGraph({
          query: REPOSITORY,
          layers: [{ id: 'infrastructure', label: 'I', nodes: [makeGraphNode(DB)] }],
          edges: [makeGraphEdge(REPOSITORY, DB)]
        })
      );
    const store = useCodeGraphStore.getState();
    store.setQuery('payment');
    await store.search();
    expect(useCodeGraphStore.getState().baseGraph).toBe(base);

    await store.expand(REPOSITORY);
    expect(ids(useCodeGraphStore.getState().graph!)).toContain(DB);
    store.removeNode(SERVICE);
    expect(ids(useCodeGraphStore.getState().graph!)).not.toContain(SERVICE);
    expect(useCodeGraphStore.getState().undoStack).toHaveLength(2);

    store.undo();
    expect(ids(useCodeGraphStore.getState().graph!)).toContain(SERVICE);
    expect(ids(useCodeGraphStore.getState().graph!)).toContain(DB);
    store.undo();
    expect(ids(useCodeGraphStore.getState().graph!)).not.toContain(DB);
    store.undo(); // nothing left: no change
    expect(useCodeGraphStore.getState().graph).toBe(base);

    await store.expand(REPOSITORY);
    store.removeNode(SERVICE);
    store.resetGraph();
    expect(useCodeGraphStore.getState().graph).toBe(base);
    expect(useCodeGraphStore.getState().undoStack).toEqual([]);
  });
});
