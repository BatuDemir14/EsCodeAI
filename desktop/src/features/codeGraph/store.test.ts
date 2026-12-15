import { beforeEach, describe, expect, it, vi } from 'vitest';
import { indexApi } from '../../services/indexApi';
import { makeGraph, makeGraphEdge, makeGraphNode, makeWorkspace } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import { useEditorStore } from '../editor/store';
import { useWorkspaceStore } from '../explorer/store';
import { openGraphNode, useCodeGraphStore, VIEW_MAX_NODES } from './store';

const multiRoot = () => {
  const workspace = makeWorkspace(['api', 'mobil']);
  useWorkspaceStore.setState({
    workspaceId: workspace.id,
    roots: workspace.roots,
    workspacePath: workspace.roots[0].path
  });
};

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('code graph store', () => {
  it('asks for one graph over the whole workspace when several roots are open', async () => {
    multiRoot();
    const graph = vi.spyOn(indexApi, 'graph').mockResolvedValue(makeGraph());
    useCodeGraphStore.setState({ query: '  payment ', depth: 3, direction: 'dependents' });

    await useCodeGraphStore.getState().search();

    expect(graph).toHaveBeenCalledWith(
      { workspaceId: 'ws-1' },
      { query: 'payment', depth: 3, direction: 'dependents', maxNodes: VIEW_MAX_NODES }
    );
    expect(useCodeGraphStore.getState()).toMatchObject({ status: 'ready', error: null });
    expect(useCodeGraphStore.getState().graph?.query).toBe('payment');
  });

  it('asks about the folder when a single folder is open, and does nothing without a query or a project', async () => {
    const graph = vi.spyOn(indexApi, 'graph').mockResolvedValue(makeGraph());

    useCodeGraphStore.setState({ query: 'payment' });
    await useCodeGraphStore.getState().search();
    expect(graph).not.toHaveBeenCalled();

    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    useCodeGraphStore.setState({ query: '   ' });
    await useCodeGraphStore.getState().search();
    expect(graph).not.toHaveBeenCalled();

    useCodeGraphStore.setState({ query: 'payment' });
    await useCodeGraphStore.getState().search();
    expect(graph).toHaveBeenCalledWith({ workspacePath: '/ws/api' }, expect.objectContaining({ query: 'payment' }));
  });

  it('reports a failed request and keeps the last graph', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    useCodeGraphStore.setState({ query: 'payment', graph: makeGraph() });
    vi.spyOn(indexApi, 'graph').mockRejectedValue(new Error('HTTP 500'));

    await useCodeGraphStore.getState().search();

    expect(useCodeGraphStore.getState()).toMatchObject({ status: 'error', error: 'HTTP 500' });
    expect(useCodeGraphStore.getState().graph).not.toBeNull();
  });

  it('ignores a slow answer once a newer search was started', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    let finishFirst: (g: ReturnType<typeof makeGraph>) => void = () => undefined;
    vi.spyOn(indexApi, 'graph')
      .mockImplementationOnce(() => new Promise((resolve) => (finishFirst = resolve)))
      .mockResolvedValueOnce(makeGraph({ query: 'second' }));

    useCodeGraphStore.setState({ query: 'first' });
    const first = useCodeGraphStore.getState().search();
    useCodeGraphStore.setState({ query: 'second' });
    await useCodeGraphStore.getState().search();
    finishFirst(makeGraph({ query: 'first' }));
    await first;

    expect(useCodeGraphStore.getState().graph?.query).toBe('second');
  });

  it('expands a node: asks for its direct neighbours and merges them in', async () => {
    multiRoot();
    const base = makeGraph();
    const repository = 'api:src/repositories/PaymentRepository.ts';
    const db = makeGraphNode('api:src/repositories/Db.ts');
    const graph = vi.spyOn(indexApi, 'graph').mockResolvedValue(
      makeGraph({
        query: repository,
        layers: [{ id: 'infrastructure', label: 'Infrastructure', nodes: [makeGraphNode(repository), db] }],
        edges: [makeGraphEdge(repository, db.id)]
      })
    );
    useCodeGraphStore.setState({ graph: base, status: 'ready', query: 'payment' });

    await useCodeGraphStore.getState().expand(repository);

    expect(graph).toHaveBeenCalledWith(
      { workspaceId: 'ws-1' },
      { nodeId: repository, depth: 1, maxNodes: 40, direction: 'both' }
    );
    const merged = useCodeGraphStore.getState().graph!;
    expect(merged.layers[3].nodes.map((n) => n.id)).toEqual([repository, db.id]);
    expect(merged.edges).toHaveLength(base.edges.length + 1);
    expect(useCodeGraphStore.getState().expandingId).toBeNull();
  });

  it('opens with a graph from the chat, or searches a query it was opened with', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    const api = vi.spyOn(indexApi, 'graph').mockResolvedValue(makeGraph({ query: 'ToolBroker' }));

    useCodeGraphStore.getState().openView({ graph: makeGraph() });
    expect(useCodeGraphStore.getState()).toMatchObject({ isOpen: true, query: 'payment', status: 'ready' });
    expect(api).not.toHaveBeenCalled();

    useCodeGraphStore.getState().closeView();
    expect(useCodeGraphStore.getState().isOpen).toBe(false);
    // Closing keeps the graph for the next time.
    expect(useCodeGraphStore.getState().graph).not.toBeNull();

    useCodeGraphStore.getState().openView({ query: 'ToolBroker' });
    await vi.waitFor(() => expect(useCodeGraphStore.getState().graph?.query).toBe('ToolBroker'));
  });

  it('opens a node at its line: root:path with several roots, the plain path with one', () => {
    const openFile = vi.spyOn(useEditorStore.getState(), 'openFile').mockResolvedValue();
    const node = makeGraphNode('api:src/services/PaymentService.ts', { line: 4 });

    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    openGraphNode(node);
    expect(openFile).toHaveBeenLastCalledWith('src/services/PaymentService.ts', 4);

    multiRoot();
    openGraphNode(node);
    expect(openFile).toHaveBeenLastCalledWith('api:src/services/PaymentService.ts', 4);
  });
});
