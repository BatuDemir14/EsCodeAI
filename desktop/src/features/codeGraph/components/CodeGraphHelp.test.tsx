import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { indexApi } from '../../../services/indexApi';
import { makeGraph, makeGraphEdge, makeGraphNode, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useWorkspaceStore } from '../../explorer/store';
import { useCodeGraphAskStore } from '../ask/store';
import { GUIDE_SEEN_KEY, useCodeGraphStore } from '../store';
import CodeGraphView from './CodeGraphView';

const REPOSITORY = 'api:src/repositories/PaymentRepository.ts';
const DB = 'api:src/db/Db.ts';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  localStorage.removeItem(GUIDE_SEEN_KEY);
  const workspace = makeWorkspace(['api', 'mobil']);
  useWorkspaceStore.setState({
    workspaceId: workspace.id,
    roots: workspace.roots,
    workspacePath: workspace.roots[0].path
  });
});

/** Opens the view on a searched graph, so "Grafiği temizle" has a search result to return to. */
async function searched() {
  vi.spyOn(indexApi, 'graph')
    .mockResolvedValueOnce(makeGraph())
    .mockResolvedValueOnce(
      makeGraph({
        query: REPOSITORY,
        layers: [{ id: 'infrastructure', label: 'I', nodes: [makeGraphNode(DB)] }],
        edges: [makeGraphEdge(REPOSITORY, DB)]
      })
    );
  localStorage.setItem(GUIDE_SEEN_KEY, 'true');
  useCodeGraphStore.getState().openView({ query: 'payment' });
  const view = render(<CodeGraphView />);
  await screen.findByText(/“payment”: 4 dosya/);
  return view;
}

describe('CodeGraphView: adding and removing files', () => {
  it('removes a file added with "+" from the drawing and the list, and undoes or resets', async () => {
    const { container } = await searched();
    const user = userEvent.setup({ delay: null });
    const undo = screen.getByRole('button', { name: 'Geri al' });
    const reset = screen.getByRole('button', { name: 'Grafiği temizle' });
    expect(undo).toBeDisabled();
    expect(reset).toBeDisabled();

    await user.click(container.querySelector(`.cg-node[data-node-id="${REPOSITORY}"] .cg-node-expand`)!);
    expect(await screen.findByRole('button', { name: /class Db, Altyapı.*Enter/ })).toBeInTheDocument();
    expect(undo).toBeEnabled();

    // "×" on the node takes it out again.
    await user.click(container.querySelector(`.cg-node[data-node-id="${DB}"] .cg-node-remove`)!);
    expect(container.querySelector(`.cg-node[data-node-id="${DB}"]`)).toBeNull();

    // Undo brings it back; "×" in the list removes it too.
    await user.click(undo);
    expect(container.querySelector(`.cg-node[data-node-id="${DB}"]`)).not.toBeNull();
    const list = screen.getByRole('group', { name: 'Katmanlara göre dosya listesi' });
    await user.click(within(list).getByRole('button', { name: 'Db grafikten çıkar' }));
    expect(container.querySelector(`.cg-node[data-node-id="${DB}"]`)).toBeNull();

    await user.click(undo);
    await user.click(screen.getByRole('button', { name: 'Grafiği temizle' }));
    expect(container.querySelectorAll('.cg-node')).toHaveLength(4);
    expect(reset).toBeDisabled();
  });

  it('removes a node from the keyboard with Delete', async () => {
    const { container } = await searched();

    screen.getByRole('button', { name: /class PaymentRepository, Altyapı.*Delete: grafikten çıkar/ }).focus();
    await userEvent.keyboard('{Delete}');

    expect(container.querySelector(`.cg-node[data-node-id="${REPOSITORY}"]`)).toBeNull();
  });
});

describe('CodeGraphView: explanations', () => {
  it('gives every control a tooltip or an accessible name that says what it does', async () => {
    const { container } = await searched();
    useCodeGraphAskStore.setState({ panelOpen: false });

    const controls = container.querySelectorAll('button, select, input, textarea, [role="button"]');
    expect(controls.length).toBeGreaterThan(20);
    const silent = [...controls].filter((el) => {
      const title = el.getAttribute('title') ?? el.querySelector(':scope > title')?.textContent ?? '';
      return !title.trim() && !(el.getAttribute('aria-label') ?? '').trim();
    });
    expect(silent.map((el) => el.outerHTML.slice(0, 80))).toEqual([]);

    // The ones the user asked about explain themselves in a sentence.
    expect(screen.getByRole('combobox', { name: /Derinlik/ })).toHaveAttribute(
      'title',
      expect.stringMatching(/kaç adım/)
    );
    const direction = screen.getByRole('combobox', { name: /Yön/ });
    expect(within(direction).getByRole('option', { name: 'Gelen: kullananlar' })).toHaveAttribute(
      'title',
      expect.stringMatching(/kullanan/)
    );
    expect(within(direction).getByRole('option', { name: 'Giden: kullandıkları' })).toHaveAttribute(
      'title',
      expect.stringMatching(/kullandığı/)
    );
    const legend = screen.getByRole('list', { name: 'Bağlantı türleri' });
    for (const item of within(legend).getAllByRole('listitem')) expect(item.getAttribute('title')).toBeTruthy();
    expect(container.querySelector('.cg-node-expand title')).toHaveTextContent(/doğrudan bağlı olduğu/);
    expect(container.querySelector('.cg-node-remove title')).toHaveTextContent(/koddan silmez/);
    expect(container.querySelector('.cg-node > title')).toHaveTextContent(/Tıklayın: dosyayı editörde/);
  });

  it('opens the guide by itself the first time only, and from the "?" button', async () => {
    useCodeGraphStore.getState().openView();
    const { unmount } = render(<CodeGraphView />);

    const guide = screen.getByRole('region', { name: 'Kod Grafiği nasıl kullanılır' });
    expect(within(guide).getAllByRole('button').length).toBeGreaterThanOrEqual(5);
    await userEvent.click(within(guide).getByRole('button', { name: 'Rehberi kapat' }));
    expect(screen.queryByRole('region', { name: 'Kod Grafiği nasıl kullanılır' })).not.toBeInTheDocument();
    unmount();

    useCodeGraphStore.getState().closeView();
    useCodeGraphStore.getState().openView();
    render(<CodeGraphView />);
    expect(screen.queryByRole('region', { name: 'Kod Grafiği nasıl kullanılır' })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Nasıl kullanılır' }));
    expect(screen.getByRole('region', { name: 'Kod Grafiği nasıl kullanılır' })).toBeInTheDocument();
  });

  it('fills the search or the question box from an example', async () => {
    localStorage.setItem(GUIDE_SEEN_KEY, 'true');
    useCodeGraphStore.getState().openView();
    render(<CodeGraphView />);

    // The empty state shows the same examples.
    const examples = screen.getByRole('list', { name: 'Örnek kullanımlar' });
    await userEvent.click(
      within(examples).getByRole('button', { name: /Bir değişikliğin neyi etkileyeceğini görmek/ })
    );
    expect(screen.getByRole('textbox', { name: 'Kavram, sembol ya da dosya adı' })).toHaveValue('PaymentRepository');
    expect(useCodeGraphStore.getState()).toMatchObject({ depth: 2, direction: 'dependents' });

    await userEvent.click(within(examples).getByRole('button', { name: /Modele sor/ }));
    expect(screen.getByRole('textbox', { name: 'Grafik hakkında soru' })).toHaveValue(
      'PaymentService nereye bağlı, ne yapıyor?'
    );
  });
});
