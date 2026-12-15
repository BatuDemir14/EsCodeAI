import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useLayoutStore } from '../../../app/layoutStore';
import { indexApi } from '../../../services/indexApi';
import { makeGraph, makeGraphNode, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useChatStore } from '../../chat/store';
import { useCodeIndexStore } from '../../codeIndex/store';
import { useEditorStore } from '../../editor/store';
import { useWorkspaceStore } from '../../explorer/store';
import CodeGraphView from '../components/CodeGraphView';
import { useCodeGraphStore } from '../store';
import { useCodeGraphAskStore } from './store';
import type { CodeGraphAskResponse } from './types';

const SERVICE = 'api:src/services/PaymentService.ts';
const CONTROLLER = 'api:src/controllers/PaymentController.ts';
const REPOSITORY = 'api:src/repositories/PaymentRepository.ts';
const SCREEN = 'mobil:src/screens/CheckoutScreen.tsx';

function okResponse(overrides: Partial<CodeGraphAskResponse> = {}): CodeGraphAskResponse {
  return {
    status: 'ok',
    message: null,
    answer: {
      structured: true,
      summary: 'PaymentService ödemeyi alır ve depoya kaydeder.',
      whatItDoes: ['Tutarı doğrular', 'PaymentRepository ile kaydeder'],
      connections: [
        {
          relation: 'caller',
          nodeId: CONTROLLER,
          label: 'PaymentController',
          path: 'src/controllers/PaymentController.ts',
          line: 8,
          note: 'post() çağırır'
        },
        {
          relation: 'dependency',
          nodeId: REPOSITORY,
          label: 'PaymentRepository',
          path: 'src/repositories/PaymentRepository.ts',
          line: 3,
          note: null
        }
      ],
      flow: [CONTROLLER, SERVICE, REPOSITORY],
      nodeIds: [CONTROLLER, SERVICE, REPOSITORY],
      rawText: '{}'
    },
    graph: null,
    context: { nodes: 4, edges: 3, snippets: 2, skippedSecretFiles: 1, truncated: false },
    providerId: 'local-lmstudio',
    providerName: 'LM Studio',
    modelId: 'gemma',
    ...overrides
  };
}

const failed = (status: string, message: string): CodeGraphAskResponse => ({
  ...okResponse(),
  status,
  message,
  answer: null,
  context: null
});

function openAsking(): void {
  const workspace = makeWorkspace(['api', 'mobil']);
  useWorkspaceStore.setState({
    workspaceId: workspace.id,
    roots: workspace.roots,
    workspacePath: workspace.roots[0].path
  });
  const graph = makeGraph();
  useCodeGraphStore.setState({ isOpen: true, graph, query: graph.query, status: 'ready' });
  useCodeGraphAskStore.setState({ panelOpen: true });
}

async function ask(question = 'Bu servis nereye bağlı, ne yapıyor?') {
  const user = userEvent.setup({ delay: null });
  await user.type(screen.getByRole('textbox', { name: 'Grafik hakkında soru' }), question);
  await user.click(screen.getByRole('button', { name: 'Sor' }));
  return user;
}

const nodeEl = (container: HTMLElement, id: string) => container.querySelector(`.cg-node[data-node-id="${id}"]`)!;

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  openAsking();
});

describe('GraphAskPanel', () => {
  it('asks about the selected file with the current model and shows the answer as a card', async () => {
    const api = vi.spyOn(indexApi, 'askStream').mockResolvedValue(okResponse());
    const { container } = render(<CodeGraphView />);
    const panel = screen.getByRole('complementary', { name: 'Modele sor' });
    expect(within(panel).getByRole('combobox', { name: 'Soru modeli' })).toBeInTheDocument();

    // While asking, a click on a file selects it instead of opening it.
    const openFile = vi.spyOn(useEditorStore.getState(), 'openFile').mockResolvedValue();
    await userEvent.click(nodeEl(container, SERVICE));
    expect(openFile).not.toHaveBeenCalled();
    expect(within(panel).getByText('Seçili:')).toBeInTheDocument();
    expect(nodeEl(container, SERVICE)).toHaveClass('is-selected');

    await ask();

    expect(api).toHaveBeenCalledWith(
      { workspaceId: 'ws-1' },
      expect.objectContaining({
        question: 'Bu servis nereye bağlı, ne yapıyor?',
        nodeId: SERVICE,
        depth: 2,
        direction: 'both',
        providerId: 'local-lmstudio',
        history: []
      }),
      expect.any(Function),
      expect.any(AbortSignal)
    );
    const card = await within(panel).findByRole('article', { name: 'Modelin yanıtı' });
    expect(within(card).getByText('PaymentService ödemeyi alır ve depoya kaydeder.')).toBeInTheDocument();
    expect(within(card).getByText('Ne yapıyor')).toBeInTheDocument();
    expect(within(card).getByText('Neye bağlı')).toBeInTheDocument();
    expect(within(card).getByText('Kim kullanıyor')).toBeInTheDocument();
    expect(within(card).getByRole('list', { name: 'Ana çağrı zinciri' })).toHaveTextContent(
      'PaymentControllerPaymentServicePaymentRepository'
    );
    expect(within(card).getByText(/1 gizli dosya gönderilmedi/)).toBeInTheDocument();
  });

  it('highlights the files and edges the answer refers to and dims the rest', async () => {
    vi.spyOn(indexApi, 'askStream').mockResolvedValue(okResponse());
    const { container } = render(<CodeGraphView />);

    await ask();
    await screen.findByRole('article', { name: 'Modelin yanıtı' });

    for (const id of [CONTROLLER, SERVICE, REPOSITORY]) expect(nodeEl(container, id)).toHaveClass('is-highlight');
    expect(nodeEl(container, SCREEN)).toHaveClass('is-dim');
    expect(container.querySelectorAll('.cg-edge.is-highlight')).toHaveLength(2);
    expect(screen.getByRole('button', { name: /class PaymentService.*yanıtta geçiyor/ })).toBeInTheDocument();
  });

  it('opens a file chip in the editor at its line', async () => {
    vi.spyOn(indexApi, 'askStream').mockResolvedValue(okResponse());
    const openFile = vi.spyOn(useEditorStore.getState(), 'openFile').mockResolvedValue();
    render(<CodeGraphView />);
    const user = await ask();

    await user.click(
      await screen.findByRole('button', { name: 'src/controllers/PaymentController.ts:8 dosyasını aç' })
    );

    expect(openFile).toHaveBeenCalledWith(CONTROLLER, 8);
    expect(useCodeGraphStore.getState().isOpen).toBe(false);
  });

  it('sends earlier answers with a follow-up, clears, and hands the Q&A to the chat', async () => {
    const api = vi.spyOn(indexApi, 'askStream').mockResolvedValue(okResponse());
    render(<CodeGraphView />);
    const user = await ask('Ne yapıyor?');
    await screen.findByRole('article', { name: 'Modelin yanıtı' });
    await ask('Peki kim kullanıyor?');

    expect(api).toHaveBeenLastCalledWith(
      expect.anything(),
      expect.objectContaining({
        query: 'payment',
        history: [{ question: 'Ne yapıyor?', answer: 'PaymentService ödemeyi alır ve depoya kaydeder.' }]
      }),
      expect.any(Function),
      expect.any(AbortSignal)
    );
    await vi.waitFor(() => expect(screen.getAllByRole('article', { name: 'Modelin yanıtı' })).toHaveLength(2));

    const insert = vi.spyOn(useChatStore.getState(), 'insertIntoPrompt');
    await user.click(screen.getByRole('button', { name: 'Sohbete aktar' }));
    const text = insert.mock.calls[0][0];
    expect(text).toContain('Soru: Ne yapıyor?');
    expect(text).toContain('- PaymentController (çağırıyor): src/controllers/PaymentController.ts:8');
    expect(text).toContain('Akış: PaymentController → PaymentService → PaymentRepository');

    useCodeGraphStore.setState({ isOpen: true });
    await user.click(screen.getByRole('button', { name: 'Temizle' }));
    expect(screen.queryByRole('article')).not.toBeInTheDocument();
  });

  it('shows a prose answer from a small model as text, with the raw reply on demand', async () => {
    vi.spyOn(indexApi, 'askStream').mockResolvedValue(
      okResponse({
        answer: {
          ...okResponse().answer!,
          structured: false,
          summary: 'Düz metin yanıt.',
          whatItDoes: [],
          connections: [],
          flow: [],
          rawText: 'Düz metin yanıt. <ham>'
        }
      })
    );
    render(<CodeGraphView />);
    const user = await ask();

    expect(await screen.findByText('Düz metin yanıt.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Ham yanıtı göster' }));
    expect(screen.getByText('Düz metin yanıt. <ham>')).toBeInTheDocument();
  });

  it('offers to index when the workspace has no index', async () => {
    vi.spyOn(indexApi, 'askStream').mockResolvedValue(failed('not-indexed', 'Bu çalışma alanı henüz indekslenmedi.'));
    const build = vi.spyOn(useCodeIndexStore.getState(), 'build').mockResolvedValue();
    render(<CodeGraphView />);

    const user = await ask('Ne?');
    expect(await screen.findByRole('alert')).toHaveTextContent('Bu çalışma alanı henüz indekslenmedi.');
    await user.click(screen.getByRole('button', { name: 'İndeksle' }));
    expect(build).toHaveBeenCalledTimes(2);
  });

  it('says when the backend cannot be reached', async () => {
    vi.spyOn(indexApi, 'askStream').mockRejectedValue(new Error('Failed to fetch'));
    render(<CodeGraphView />);

    await ask('Ne?');
    expect(await screen.findByRole('alert')).toHaveTextContent('Sunucuya ulaşılamadı: Failed to fetch');
  });

  it('sends the user to Model Studio when the model is offline or missing', async () => {
    vi.spyOn(indexApi, 'askStream').mockResolvedValue(
      failed('model-offline', 'LM Studio / gemma çalışmıyor ya da yanıt vermiyor.')
    );
    render(<CodeGraphView />);

    const user = await ask('Ne?');
    expect(await screen.findByRole('alert')).toHaveTextContent('çalışmıyor');
    await user.click(screen.getByRole('button', { name: "Model Studio'yu aç" }));
    expect(useLayoutStore.getState().settingsModalCat).toBe('models');
    expect(useCodeGraphStore.getState().isOpen).toBe(false);
  });

  it('adds files the answer refers to that are not drawn yet', async () => {
    const extra = makeGraphNode('api:src/models/PaymentDto.ts');
    vi.spyOn(indexApi, 'askStream').mockResolvedValue(
      okResponse({
        answer: { ...okResponse().answer!, nodeIds: [SERVICE, extra.id] },
        graph: makeGraph({ query: 'x', layers: [{ id: 'domain', label: 'Domain', nodes: [extra] }], edges: [] })
      })
    );
    const { container } = render(<CodeGraphView />);

    await ask();

    await vi.waitFor(() => expect(nodeEl(container, extra.id)).toHaveClass('is-highlight'));
  });
});
