import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { indexApi } from '../../../services/indexApi';
import { makeGraph, makeGraphEdge, makeGraphNode, makeLargeGraph, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useCodeIndexStore } from '../../codeIndex/store';
import { useEditorStore } from '../../editor/store';
import { useWorkspaceStore } from '../../explorer/store';
import { useCodeGraphStore } from '../store';
import CodeGraphView from './CodeGraphView';

const SERVICE =
  /class PaymentService, Uygulama \(Application\) katmanı, src\/services\/PaymentService.ts:4, sorguyla eşleşti/;

function openWorkspace(): void {
  const workspace = makeWorkspace(['api', 'mobil']);
  useWorkspaceStore.setState({
    workspaceId: workspace.id,
    roots: workspace.roots,
    workspacePath: workspace.roots[0].path
  });
}

const show = (graph = makeGraph()) =>
  useCodeGraphStore.setState({ isOpen: true, graph, query: graph.query, status: 'ready' });

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  openWorkspace();
});

describe('CodeGraphView', () => {
  it('searches the workspace and draws the files grouped by layer, with edges and a legend', async () => {
    const api = vi.spyOn(indexApi, 'graph').mockResolvedValue(makeGraph());
    useCodeGraphStore.setState({ isOpen: true });
    const user = userEvent.setup();
    const { container } = render(<CodeGraphView />);

    const dialog = screen.getByRole('dialog', { name: 'Kod Grafiği' });
    expect(within(dialog).getByText(/Bir kavram, sembol ya da dosya adı yazıp arayın/)).toBeInTheDocument();
    const input = within(dialog).getByRole('textbox', { name: 'Kavram, sembol ya da dosya adı' });
    expect(input).toHaveFocus();
    await user.type(input, 'payment{Enter}');

    expect(api).toHaveBeenCalledWith(
      { workspaceId: 'ws-1' },
      expect.objectContaining({ query: 'payment', depth: 2, direction: 'both' })
    );
    expect(await within(dialog).findByText('“payment”: 4 dosya · 4 katman · 3 bağlantı')).toBeInTheDocument();
    // One labelled band per layer, in order.
    expect([...container.querySelectorAll('.cg-band')].map((b) => b.getAttribute('data-layer'))).toEqual([
      'ui',
      'api',
      'application',
      'infrastructure'
    ]);
    expect(container.querySelector('.cg-band text')).toHaveTextContent('Arayüz (UI) · 1');
    // Every file is a node; the match is marked; edges are drawn, the cross-root one dashed.
    expect(container.querySelectorAll('.cg-node')).toHaveLength(4);
    expect(within(dialog).getByRole('button', { name: SERVICE })).toHaveClass('is-seed');
    expect(container.querySelectorAll('.cg-svg .cg-edge')).toHaveLength(3);
    expect(container.querySelectorAll('.cg-svg .cg-edge.is-cross-root')).toHaveLength(1);
    expect(container.querySelector('.cg-svg .cg-edge.is-cross-root title')).toHaveTextContent(
      'çağırır: PaymentService (kökler arası)'
    );
    // Legend of the edge kinds and the note that layers are inferred.
    const legend = within(dialog).getByRole('list', { name: 'Bağlantı türleri' });
    expect(within(legend).getAllByRole('listitem')).toHaveLength(6);
    expect(within(dialog).getByRole('note')).toHaveTextContent(/Katmanlar proje ve klasör adlarından tahmin edilir/);
  });

  it('opens the file of a clicked node at its line and closes the view', async () => {
    const openFile = vi.spyOn(useEditorStore.getState(), 'openFile').mockResolvedValue();
    show();
    render(<CodeGraphView />);

    await userEvent.click(screen.getByRole('button', { name: SERVICE }));

    expect(openFile).toHaveBeenCalledWith('api:src/services/PaymentService.ts', 4);
    expect(useCodeGraphStore.getState().isOpen).toBe(false);
  });

  it('is operable from the keyboard: Enter opens, E expands, + - 0 zoom, arrows pan, Escape closes', async () => {
    const openFile = vi.spyOn(useEditorStore.getState(), 'openFile').mockResolvedValue();
    const repository = 'api:src/repositories/PaymentRepository.ts';
    const db = makeGraphNode('api:src/repositories/Db.ts');
    const api = vi.spyOn(indexApi, 'graph').mockResolvedValue(
      makeGraph({
        query: repository,
        layers: [{ id: 'infrastructure', label: 'Infrastructure', nodes: [makeGraphNode(repository), db] }],
        edges: [makeGraphEdge(repository, db.id)]
      })
    );
    show();
    const user = userEvent.setup();
    const { container } = render(<CodeGraphView />);

    // E on a focused node asks for its neighbours and adds them.
    screen.getByRole('button', { name: /class PaymentRepository, Altyapı.*E: komşuları genişlet/ }).focus();
    await user.keyboard('e');
    expect(api).toHaveBeenCalledWith(
      { workspaceId: 'ws-1' },
      { nodeId: repository, depth: 1, maxNodes: 40, direction: 'both' }
    );
    expect(await screen.findByRole('button', { name: /class Db, Altyapı.*Enter: dosyayı aç/ })).toBeInTheDocument();
    expect(container.querySelectorAll('.cg-node')).toHaveLength(5);

    // Zoom and pan from the keyboard on the focused drawing.
    const viewport = screen.getByRole('group', { name: /Kod grafiği: 5 dosya, 4 katman, 4 bağlantı/ });
    const transform = () => container.querySelector('.cg-svg > g')!.getAttribute('transform');
    viewport.focus();
    await user.keyboard('0');
    const fitted = transform();
    await user.keyboard('+');
    expect(screen.getByText('%125')).toBeInTheDocument();
    await user.keyboard('-');
    expect(screen.getByText('%100')).toBeInTheDocument();
    await user.keyboard('{ArrowRight}{ArrowDown}');
    expect(transform()).not.toBe(fitted);
    await user.keyboard('0');
    expect(transform()).toBe(fitted);
    // The zoom buttons do the same.
    await user.click(screen.getByRole('button', { name: 'Yakınlaştır' }));
    expect(screen.getByText('%125')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Tümünü sığdır' }));
    expect(screen.getByText('%100')).toBeInTheDocument();

    // Enter on a node opens it; Escape closes the view.
    screen.getByRole('button', { name: /class Db, Altyapı.*Enter: dosyayı aç/ }).focus();
    await user.keyboard('{Enter}');
    expect(openFile).toHaveBeenCalledWith('api:src/repositories/Db.ts', 3);
    useCodeGraphStore.setState({ isOpen: true });
    await user.keyboard('{Escape}');
    expect(useCodeGraphStore.getState().isOpen).toBe(false);
  });

  it('mirrors the drawing as a list by layer that works without the picture', async () => {
    const openFile = vi.spyOn(useEditorStore.getState(), 'openFile').mockResolvedValue();
    const expand = vi.spyOn(indexApi, 'graph').mockResolvedValue(makeGraph({ layers: [], edges: [] }));
    show();
    render(<CodeGraphView />);

    const list = screen.getByRole('group', { name: 'Katmanlara göre dosya listesi' });
    expect([...list.querySelectorAll('summary')].map((s) => s.textContent)).toEqual([
      'Arayüz (UI) 1 dosya',
      'API 1 dosya',
      'Uygulama (Application) 1 dosya',
      'Altyapı (Infrastructure) 1 dosya'
    ]);
    expect(within(list).getByText('mobil:src/screens/CheckoutScreen.tsx:3')).toBeInTheDocument();
    expect(within(list).getByText('Kullandığı: PaymentService (çağırır)')).toBeInTheDocument();

    await userEvent.click(within(list).getByRole('button', { name: 'PaymentController komşularını genişlet' }));
    expect(expand).toHaveBeenCalledWith(
      { workspaceId: 'ws-1' },
      expect.objectContaining({ nodeId: 'api:src/controllers/PaymentController.ts' })
    );

    await userEvent.click(within(list).getByRole('button', { name: /function CheckoutScreen.*dosyasını aç/ }));
    expect(openFile).toHaveBeenCalledWith('mobil:src/screens/CheckoutScreen.tsx', 3);
  });

  it('offers to index a workspace that has no index', async () => {
    const build = vi.spyOn(useCodeIndexStore.getState(), 'build').mockResolvedValue();
    show(makeGraph({ indexed: false, layers: [], edges: [], unindexedRoots: ['api', 'mobil'] }));
    render(<CodeGraphView />);

    expect(screen.getByText(/Bu çalışma alanı henüz indekslenmedi/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'İndeksle' }));

    expect(build.mock.calls).toEqual([
      ['/ws/api', false],
      ['/ws/mobil', false]
    ]);
  });

  it('explains an empty result, a truncated graph, roots without an index and a failed request', async () => {
    show(makeGraph({ query: 'nothing', layers: [], edges: [] }));
    const { unmount } = render(<CodeGraphView />);
    expect(screen.getByText(/“nothing” ile eşleşen sembol ya da dosya yok/)).toBeInTheDocument();
    unmount();

    show(
      makeGraph({ truncated: { nodes: true, depth: true, seeds: false }, maxNodes: 150, unindexedRoots: ['mobil'] })
    );
    const second = render(<CodeGraphView />);
    expect(screen.getByText(/Düğüm sınırına \(150\) ulaşıldı/)).toBeInTheDocument();
    expect(screen.getByText('Son seviyedeki dosyalar daha fazla genişletilmedi.')).toBeInTheDocument();
    expect(screen.getByText('İndekslenmemiş kökler grafikte yok: mobil')).toBeInTheDocument();
    second.unmount();

    vi.spyOn(indexApi, 'graph').mockRejectedValue(new Error('HTTP 500'));
    useCodeGraphStore.setState({ isOpen: true, graph: null, query: 'payment', status: 'idle' });
    render(<CodeGraphView />);
    await userEvent.click(screen.getByRole('button', { name: 'Ara' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Grafik alınamadı: HTTP 500');
  });

  it('asks for a project when none is open', () => {
    resetStores();
    useCodeGraphStore.setState({ isOpen: true });
    render(<CodeGraphView />);

    expect(screen.getByText('Grafiği görmek için önce bir proje klasörü açın.')).toBeInTheDocument();
  });

  it('renders 300 files with 600 edges, and panning or zooming does not re-render them', async () => {
    show(makeLargeGraph(300));
    const started = performance.now();
    const { container } = render(<CodeGraphView />);
    const renderMs = performance.now() - started;

    expect(container.querySelectorAll('.cg-node')).toHaveLength(300);
    expect(container.querySelectorAll('.cg-svg .cg-edge')).toHaveLength(600);

    // Pan and zoom only change the transform of the one parent group: the node elements stay the same.
    const firstNode = container.querySelector('.cg-node');
    const viewport = screen.getByRole('group', { name: /Kod grafiği: 300 dosya/ });
    viewport.focus();
    const user = userEvent.setup();
    const panStarted = performance.now();
    await user.keyboard('{ArrowRight}{ArrowRight}{ArrowDown}+++--');
    const panMs = (performance.now() - panStarted) / 8;
    expect(container.querySelector('.cg-node')).toBe(firstNode);
    expect(container.querySelector('.cg-svg > g')!.getAttribute('transform')).toMatch(/scale\(1\.25\)/);

    console.info(
      `[code-graph] 300 nodes / 600 edges: first render ${renderMs.toFixed(0)} ms, pan/zoom step ${panMs.toFixed(1)} ms (jsdom)`
    );
    // Timings are printed, not asserted: jsdom on a loaded CI machine says little about a real browser.
  });
});
