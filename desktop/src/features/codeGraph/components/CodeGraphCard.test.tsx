import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { makeGraph, makeTool, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useEditorStore } from '../../editor/store';
import { useWorkspaceStore } from '../../explorer/store';
import { useCodeGraphStore } from '../store';
import { CodeGraphCard } from './CodeGraphCard';
import { ToolResultCards } from './ToolResultCards';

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

describe('CodeGraphCard', () => {
  it('summarises the graph layer by layer and says the layers are inferred', async () => {
    render(<CodeGraphCard graph={makeGraph()} />);

    const card = screen.getByRole('region', { name: 'Kod grafiği: payment' });
    expect(within(card).getByText('4 dosya · 4 katman · 3 bağlantı')).toBeInTheDocument();
    const layers = within(within(card).getByRole('list', { name: 'Katmanlar' })).getAllByRole('listitem');
    expect(layers.map((l) => l.textContent)).toEqual([
      'Arayüz (UI) 1',
      'API 1',
      'Uygulama (Application) 1',
      'Altyapı (Infrastructure) 1'
    ]);
    expect(within(card).getByRole('note')).toHaveTextContent(/tahmin edilir/);
    // The drawing arrives lazily, with every file as a focusable button.
    expect(
      await within(card).findByRole('button', { name: /class PaymentService, Uygulama.*Enter: dosyayı aç/ })
    ).toBeInTheDocument();
  });

  it('opens the same graph in the graph view', async () => {
    const graph = makeGraph();
    render(<CodeGraphCard graph={graph} />);

    await userEvent.click(screen.getByRole('button', { name: 'Grafik görünümünde aç' }));

    expect(useCodeGraphStore.getState()).toMatchObject({ isOpen: true, graph, query: 'payment', status: 'ready' });
  });

  it('is operable with the keyboard alone: list, file and graph view', async () => {
    const openFile = vi.spyOn(useEditorStore.getState(), 'openFile').mockResolvedValue();
    const user = userEvent.setup();
    render(<CodeGraphCard graph={makeGraph()} />);
    await screen.findByRole('button', { name: /class PaymentService, Uygulama.*Enter: dosyayı aç/ });

    // First stop: the "open in graph view" button.
    await user.tab();
    expect(screen.getByRole('button', { name: 'Grafik görünümünde aç' })).toHaveFocus();

    // A file of the drawing opens with Enter, at its line, addressed with its root.
    const node = screen.getByRole('button', { name: /class PaymentService, Uygulama.*Enter: dosyayı aç/ });
    node.focus();
    await user.keyboard('{Enter}');
    expect(openFile).toHaveBeenLastCalledWith('api:src/services/PaymentService.ts', 4);

    // The list twin: opened from its summary, each file a real button.
    await user.click(screen.getByText('Liste olarak göster (katmanlara göre)'));
    const list = screen.getByRole('group', { name: 'Katmanlara göre dosya listesi' });
    const repository = within(list).getByRole('button', { name: /class PaymentRepository.*dosyasını aç/ });
    repository.focus();
    await user.keyboard('{Enter}');
    expect(openFile).toHaveBeenLastCalledWith('api:src/repositories/PaymentRepository.ts', 3);
    expect(within(list).getByText('Kullandığı: PaymentRepository (kullanır)')).toBeInTheDocument();
    expect(
      within(list).getByText('Kullanan: PaymentController (içe aktarır), CheckoutScreen (çağırır)')
    ).toBeInTheDocument();
  });

  it('says what a truncated graph leaves out', () => {
    render(
      <CodeGraphCard graph={makeGraph({ truncated: { nodes: true, depth: false, seeds: false }, maxNodes: 40 })} />
    );

    expect(screen.getByText(/Düğüm sınırına \(40\) ulaşıldı/)).toBeInTheDocument();
  });

  it('shows nothing for a graph without files', () => {
    const { container } = render(<CodeGraphCard graph={makeGraph({ layers: [], edges: [] })} />);

    expect(container).toBeEmptyDOMElement();
  });
});

describe('ToolResultCards', () => {
  it('shows a card for each code_graph call that carries a graph, and nothing for other tools', async () => {
    const tools = [
      makeTool({ callId: 'a', toolName: 'read_file', displayJson: JSON.stringify(makeGraph()) }),
      makeTool({ callId: 'b', toolName: 'code_graph', displayJson: JSON.stringify(makeGraph()) }),
      makeTool({ callId: 'c', toolName: 'code_graph', displayJson: null }),
      makeTool({ callId: 'd', toolName: 'code_graph', displayJson: '{broken' })
    ];

    render(<ToolResultCards tools={tools} />);

    expect(await screen.findAllByRole('region', { name: /Kod grafiği/ })).toHaveLength(1);
  });
});
