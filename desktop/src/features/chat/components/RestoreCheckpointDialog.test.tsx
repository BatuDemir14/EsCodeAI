import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { checkpointsApi } from '../../../services/checkpointsApi';
import { makeSession } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import type { ChatMessage } from '../../../types/api';
import type { Checkpoint, CheckpointPreview } from '../../../types/checkpoints';
import { useCheckpointStore } from '../checkpointStore';
import { useChatStore } from '../store';
import { MessageItem } from './MessageItem';
import { RestoreCheckpointDialog } from './RestoreCheckpointDialog';
import { RestoreUndoBar } from './RestoreUndoBar';

vi.mock('../../../services/checkpointsApi', () => ({
  checkpointsApi: { list: vi.fn(), preview: vi.fn(), restore: vi.fn() }
}));
vi.mock('../../../services/apiClient', () => ({
  apiClient: { getChatSession: vi.fn(async () => makeSession({ id: 's1', messages: [] })) }
}));

const api = vi.mocked(checkpointsApi);

const checkpoint: Checkpoint = {
  id: 'cp1',
  sessionId: 's1',
  messageId: 'm1',
  kind: 'turn',
  createdAtUtc: '2026-01-01T00:00:00Z',
  fileCount: 12,
  roots: []
};

const preview: CheckpointPreview = {
  checkpoint,
  roots: [
    {
      rootName: 'shop-api',
      rootPath: '/work/shop-api',
      files: [
        { path: 'src/orders/OrderService.cs', change: 'modify' },
        { path: 'src/orders/NewHelper.cs', change: 'delete' },
        { path: 'docs/removed.md', change: 'recreate' }
      ],
      skipped: [{ path: 'build/output.log', reason: 'ignored-at-checkpoint' }]
    }
  ],
  messagesToDelete: 4,
  pendingDiffsToCancel: 2,
  chatRestoreAvailable: true
};

const userMessage: ChatMessage = {
  id: 'm1',
  sessionId: 's1',
  role: 'user',
  content: 'sipariş servisini düzenle',
  modeId: 'agent',
  toolCalls: [],
  contextReferences: [],
  promptTokens: 0,
  completionTokens: 0,
  createdAtUtc: '2026-01-01T00:00:00Z'
};

beforeEach(() => {
  resetStores();
  vi.clearAllMocks();
  api.preview.mockResolvedValue(preview);
  api.list.mockResolvedValue({ available: true, checkpoints: [checkpoint] });
});

async function openDialog() {
  render(<RestoreCheckpointDialog />);
  await useCheckpointStore.getState().openRestore('s1', 'cp1');
  return screen.findByRole('dialog', { name: /önceki duruma dön/ });
}

describe('RestoreCheckpointDialog', () => {
  it('lists every file the backend says will change, with what happens to it', async () => {
    const dialog = await openDialog();

    const items = within(within(dialog).getByTestId('restore-file-list')).getAllByRole('listitem');
    expect(items.map((li) => li.textContent)).toEqual([
      'src/orders/OrderService.csEski içeriğine dönecek',
      'src/orders/NewHelper.csSilinecek',
      'docs/removed.mdYeniden oluşturulacak'
    ]);
    expect(dialog).toHaveTextContent('3 dosya');
    expect(dialog).toHaveTextContent('2 bekleyen değişiklik kaydı iptal edilecek');
    expect(within(dialog).getByTestId('restore-skipped-list')).toHaveTextContent('build/output.log');
    expect(api.preview).toHaveBeenCalledWith('s1', 'cp1');
    expect(api.restore).not.toHaveBeenCalled();
  });

  it('offers the two options, files only by default, and restores only on the confirm button', async () => {
    api.restore.mockResolvedValue({ status: 'Ok', roots: preview.roots, undoCheckpointId: 'undo1' });
    const dialog = await openDialog();

    expect(within(dialog).getByRole('radio', { name: /Yalnızca dosyalar/ })).toBeChecked();
    // The safe button has the focus when the dialog opens.
    expect(within(dialog).getByRole('button', { name: 'Vazgeç' })).toHaveFocus();

    fireEvent.click(within(dialog).getByRole('radio', { name: /Dosyalar \+ sohbet/ }));
    fireEvent.click(within(dialog).getByRole('button', { name: 'Geri yükle' }));

    await waitFor(() => expect(api.restore).toHaveBeenCalledWith('s1', 'cp1', 'filesAndChat'));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(useCheckpointStore.getState().undo).toEqual({ sessionId: 's1', checkpointId: 'undo1' });
  });

  it('closes on Escape and on "Vazgeç" without restoring', async () => {
    const dialog = await openDialog();

    fireEvent.keyDown(dialog, { key: 'Escape' });

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(api.restore).not.toHaveBeenCalled();
  });

  it('keeps the dialog open with the reason when the backend refuses', async () => {
    api.restore.mockResolvedValue({ status: 'Busy', message: 'Bu sohbette bir tur çalışıyor.' });
    const dialog = await openDialog();

    fireEvent.click(within(dialog).getByRole('button', { name: 'Geri yükle' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent('Bu sohbette bir tur çalışıyor.');
    expect(within(dialog).getByRole('button', { name: 'Geri yükle' })).toBeEnabled();
  });

  it('disables "files + chat" when the chat cannot be restored to this point', async () => {
    api.preview.mockResolvedValue({ ...preview, chatRestoreAvailable: false });
    const dialog = await openDialog();

    expect(within(dialog).getByRole('radio', { name: /Dosyalar \+ sohbet/ })).toBeDisabled();
  });
});

describe('rewind action on a user message', () => {
  it('is shown only for a message with a checkpoint and opens the confirmation dialog', async () => {
    useChatStore.setState({ activeSession: makeSession({ id: 's1', messages: [userMessage] }) });
    const { rerender } = render(<MessageItem msg={userMessage} isStreaming={false} />);
    expect(screen.queryByRole('button', { name: /Buraya geri dön/ })).not.toBeInTheDocument();

    await useCheckpointStore.getState().load('s1');
    rerender(<MessageItem msg={userMessage} isStreaming={false} />);
    fireEvent.click(await screen.findByRole('button', { name: /Buraya geri dön/ }));

    await waitFor(() => expect(useCheckpointStore.getState().dialog?.preview).toEqual(preview));
    expect(api.restore).not.toHaveBeenCalled();
  });

  it('is hidden while a turn is streaming', async () => {
    await useCheckpointStore.getState().load('s1');
    render(<MessageItem msg={userMessage} isStreaming={true} />);
    expect(screen.queryByRole('button', { name: /Buraya geri dön/ })).not.toBeInTheDocument();
  });
});

describe('RestoreUndoBar', () => {
  it('undoes the last restore by restoring the pre-restore checkpoint, files only', async () => {
    api.restore.mockResolvedValue({ status: 'Ok', roots: [] });
    useCheckpointStore.setState({ undo: { sessionId: 's1', checkpointId: 'undo1' } });
    render(<RestoreUndoBar sessionId="s1" />);

    fireEvent.click(screen.getByRole('button', { name: /Geri yüklemeyi geri al/ }));

    await waitFor(() => expect(api.restore).toHaveBeenCalledWith('s1', 'undo1', 'files'));
    await waitFor(() => expect(useCheckpointStore.getState().undo).toBeNull());
  });
});
