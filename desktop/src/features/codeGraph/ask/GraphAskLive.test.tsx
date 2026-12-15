import { act, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { indexApi } from '../../../services/indexApi';
import { makeGraph, makeGraphEdge, makeGraphNode, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useEditorStore } from '../../editor/store';
import { useWorkspaceStore } from '../../explorer/store';
import CodeGraphView from '../components/CodeGraphView';
import { useCodeGraphStore } from '../store';
import { useCodeGraphAskStore } from './store';
import type { CodeGraphAnswer, CodeGraphAskEvent, CodeGraphAskResponse } from './types';

const SERVICE = 'api:src/services/PaymentService.ts';
const CONTROLLER = 'api:src/controllers/PaymentController.ts';

function response(answer: Partial<CodeGraphAnswer>): CodeGraphAskResponse {
  return {
    status: 'ok',
    message: null,
    answer: {
      structured: false,
      summary: '',
      whatItDoes: [],
      connections: [],
      flow: [],
      nodeIds: [],
      rawText: '',
      ...answer
    },
    graph: null,
    context: null,
    providerId: 'gemini',
    providerName: 'Google Gemini',
    modelId: 'gemini-3.5-flash'
  };
}

/** An askStream double: the test drives its events and decides when (and how) it ends. */
function controllableStream() {
  let emit: (event: CodeGraphAskEvent) => void = () => undefined;
  let finish: (r: CodeGraphAskResponse) => void = () => undefined;
  let signal: AbortSignal | undefined;
  const spy = vi.spyOn(indexApi, 'askStream').mockImplementation((_where, _request, onEvent, abort) => {
    emit = onEvent;
    signal = abort;
    return new Promise<CodeGraphAskResponse>((resolve, reject) => {
      finish = resolve;
      abort?.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError')));
    });
  });
  return {
    spy,
    emit: (event: CodeGraphAskEvent) => act(() => emit(event)),
    finish: (r: CodeGraphAskResponse) => act(async () => finish(r)),
    signal: () => signal
  };
}

async function ask(question = 'useAuth nereye bağlı?') {
  const user = userEvent.setup({ delay: null });
  await user.type(screen.getByRole('textbox', { name: 'Grafik hakkında soru' }), question);
  await user.click(screen.getByRole('button', { name: 'Sor' }));
  return user;
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  const workspace = makeWorkspace(['api', 'mobil']);
  useWorkspaceStore.setState({
    workspaceId: workspace.id,
    roots: workspace.roots,
    workspacePath: workspace.roots[0].path
  });
  const graph = makeGraph();
  useCodeGraphStore.setState({ isOpen: true, graph, baseGraph: graph, query: graph.query, status: 'ready' });
  useCodeGraphAskStore.setState({ panelOpen: true });
});

describe('Modele sor, live', () => {
  it('shows the text as it streams, with file names for handles, the elapsed time and the model', async () => {
    const stream = controllableStream();
    render(<CodeGraphView />);
    await ask();

    const pending = screen.getByRole('status', { name: 'Model yanıtlıyor' });
    expect(pending).toHaveTextContent(/Model yanıtlıyor… 0 sn/);
    stream.emit({
      type: 'context',
      handles: { N2: SERVICE },
      providerName: 'Google Gemini',
      modelId: 'gemini-3.5-flash'
    });
    stream.emit({ type: 'delta', text: '## Özet\n- `N2` ödemeyi ' });
    stream.emit({ type: 'delta', text: 'kaydeder' });

    expect(pending).toHaveTextContent('Google Gemini · gemini-3.5-flash');
    expect(within(pending).getByRole('heading', { name: 'Özet' })).toBeInTheDocument();
    expect(within(pending).getByText('src/services/PaymentService.ts')).toBeInTheDocument();
    expect(pending).toHaveTextContent('ödemeyi kaydeder');

    await stream.finish(response({ summary: 'Bitti.', rawText: 'Bitti.' }));
    expect(screen.queryByRole('status', { name: 'Model yanıtlıyor' })).not.toBeInTheDocument();
    expect(screen.getByRole('article', { name: 'Modelin yanıtı' })).toHaveTextContent('Bitti.');
  });

  it('cancels the request: the HTTP call is aborted and the partial text stays', async () => {
    const stream = controllableStream();
    render(<CodeGraphView />);
    const user = await ask();
    stream.emit({ type: 'delta', text: 'Yarım kalan yanıt' });

    await user.click(screen.getByRole('button', { name: 'İptal' }));

    expect(stream.signal()?.aborted).toBe(true);
    expect(await screen.findByText('İptal edildi.')).toBeInTheDocument();
    expect(screen.getByText('Yarım kalan yanıt')).toBeInTheDocument();
    // A new question can be asked right away.
    expect(screen.getByRole('textbox', { name: 'Grafik hakkında soru' })).toBeEnabled();
  });

  it('renders a markdown answer whole, with file links that open the file', async () => {
    const markdown =
      '## useAuth\nGiriş akışını yönetir.\n\n### Kim kullanıyor\n- `src/controllers/PaymentController.ts`: çağırır\n- Son madde';
    vi.spyOn(indexApi, 'askStream').mockResolvedValue(
      response({ summary: markdown, rawText: markdown, nodeIds: [CONTROLLER], connections: [] })
    );
    const openFile = vi.spyOn(useEditorStore.getState(), 'openFile').mockResolvedValue();
    render(<CodeGraphView />);
    const user = await ask();

    const card = await screen.findByRole('article', { name: 'Modelin yanıtı' });
    expect(within(card).getByRole('heading', { name: 'useAuth' })).toBeInTheDocument();
    expect(within(card).getByRole('heading', { name: 'Kim kullanıyor' })).toBeInTheDocument();
    expect(within(card).getByText('Son madde')).toBeInTheDocument();
    await user.click(within(card).getByText('src/controllers/PaymentController.ts'));
    expect(openFile).toHaveBeenCalledWith(CONTROLLER, 3);
  });

  it('says when the answer was cut off and continues it with "Devam et"', async () => {
    const spy = vi
      .spyOn(indexApi, 'askStream')
      .mockResolvedValueOnce(
        response({
          summary: '## Özet\nPaymentService ödemeyi',
          rawText: '## Özet\nPaymentService ödemeyi',
          truncated: true
        })
      )
      .mockResolvedValueOnce(response({ summary: '## Özet\nPaymentService ödemeyi kaydeder.', rawText: 'x' }));
    render(<CodeGraphView />);
    const user = await ask();

    expect(await screen.findByText('Yanıt uzunluk sınırında kesildi.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Devam et' }));

    expect(spy).toHaveBeenLastCalledWith(
      expect.anything(),
      expect.objectContaining({ question: 'useAuth nereye bağlı?', continueFrom: '## Özet\nPaymentService ödemeyi' }),
      expect.any(Function),
      expect.any(AbortSignal)
    );
    expect(await screen.findByText('PaymentService ödemeyi kaydeder.')).toBeInTheDocument();
    expect(screen.queryByText('Yanıt uzunluk sınırında kesildi.')).not.toBeInTheDocument();
    expect(screen.getAllByRole('article', { name: 'Modelin yanıtı' })).toHaveLength(1);
  });
});

describe('"+" without new neighbours', () => {
  it('says so and marks the "+" as done instead of doing nothing', async () => {
    useCodeGraphAskStore.setState({ panelOpen: false });
    const repository = 'api:src/repositories/PaymentRepository.ts';
    const graph = vi.spyOn(indexApi, 'graph').mockResolvedValue(
      makeGraph({
        query: repository,
        layers: [{ id: 'application', label: 'A', nodes: [makeGraphNode(SERVICE)] }],
        edges: [makeGraphEdge(SERVICE, repository, { kind: 'references', target: 'PaymentRepository', line: 5 })]
      })
    );
    render(<CodeGraphView />);
    const user = userEvent.setup({ delay: null });

    await user.click(screen.getAllByRole('button', { name: 'PaymentRepository komşularını genişlet' })[0]);

    expect(
      await screen.findByText('Yeni bağlantı yok: PaymentRepository için tüm komşular zaten grafikte.')
    ).toBeInTheDocument();
    expect(screen.getByText('“payment”: 4 dosya · 4 katman · 3 bağlantı')).toBeInTheDocument();
    const done = screen.getAllByRole('button', { name: 'PaymentRepository: tüm komşular zaten grafikte' });
    expect(done.length).toBe(2); // the node in the drawing and its row in the list
    expect(done[0]).toHaveAttribute('aria-disabled', 'true');

    // Pressing it again explains without asking the backend again.
    await user.click(done[1]);
    expect(graph).toHaveBeenCalledTimes(1);
  });
});
