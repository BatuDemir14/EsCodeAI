import { create } from 'zustand';
import { checkpointsApi } from '../../services/checkpointsApi';
import { errorMessage } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';
import type { Checkpoint, CheckpointPreview, CheckpointRestoreMode } from '../../types/checkpoints';
import { useEditorStore } from '../editor/store';
import { useWorkspaceStore } from '../explorer/store';
import { useChatStore } from './store';

/** The confirmation dialog of one restore. */
export interface RestoreDialogState {
  sessionId: string;
  checkpointId: string;
  /** Null while the backend computes which files would change. */
  preview: CheckpointPreview | null;
  error: string | null;
  restoring: boolean;
}

interface CheckpointState {
  /** Session the loaded checkpoints belong to. */
  sessionId: string;
  /** Checkpoint id by the user message it was taken before. */
  byMessageId: Record<string, string>;
  dialog: RestoreDialogState | null;
  /** Set after a restore that changed files: restoring this checkpoint puts them back. */
  undo: { sessionId: string; checkpointId: string } | null;

  load: (sessionId: string) => Promise<void>;
  /** Opens the confirmation dialog and asks the backend what the restore would change. */
  openRestore: (sessionId: string, checkpointId: string) => Promise<void>;
  closeRestore: () => void;
  confirmRestore: (mode: CheckpointRestoreMode) => Promise<void>;
  undoLastRestore: () => Promise<void>;
  dismissUndo: () => void;
}

function index(checkpoints: Checkpoint[]): Record<string, string> {
  const map: Record<string, string> = {};
  for (const c of checkpoints) {
    if (c.kind === 'turn' && c.messageId) map[c.messageId] = c.id;
  }
  return map;
}

/** After files changed on disk: reload the session, the tree, pending diffs and unmodified open tabs. */
async function refreshAfterRestore(sessionId: string): Promise<void> {
  const workspace = useWorkspaceStore.getState();
  await Promise.allSettled([
    useChatStore.getState().selectSession(sessionId),
    workspace.workspacePath ? workspace.refresh(workspace.workspacePath) : Promise.resolve()
  ]);
  await useEditorStore.getState().reloadCleanFilesFromDisk(workspace.workspacePath);
}

export const useCheckpointStore = create<CheckpointState>((set, get) => ({
  sessionId: '',
  byMessageId: {},
  dialog: null,
  undo: null,

  load: async (sessionId) => {
    if (!sessionId) {
      set({ sessionId: '', byMessageId: {} });
      return;
    }
    try {
      const list = await checkpointsApi.list(sessionId);
      set({ sessionId, byMessageId: list.available ? index(list.checkpoints) : {} });
    } catch {
      // No checkpoints to offer; the chat works without them.
      set({ sessionId, byMessageId: {} });
    }
  },

  openRestore: async (sessionId, checkpointId) => {
    set({ dialog: { sessionId, checkpointId, preview: null, error: null, restoring: false } });
    try {
      const preview = await checkpointsApi.preview(sessionId, checkpointId);
      const dialog = get().dialog;
      if (dialog?.checkpointId === checkpointId) set({ dialog: { ...dialog, preview } });
    } catch (err: unknown) {
      const dialog = get().dialog;
      if (dialog?.checkpointId === checkpointId) set({ dialog: { ...dialog, error: errorMessage(err) } });
    }
  },

  closeRestore: () => {
    if (!get().dialog?.restoring) set({ dialog: null });
  },

  confirmRestore: async (mode) => {
    const dialog = get().dialog;
    if (!dialog || !dialog.preview || dialog.restoring) return;
    set({ dialog: { ...dialog, restoring: true, error: null } });

    let result;
    try {
      result = await checkpointsApi.restore(dialog.sessionId, dialog.checkpointId, mode);
    } catch (err: unknown) {
      set({ dialog: { ...dialog, restoring: false, error: errorMessage(err) } });
      return;
    }

    if (result.status !== 'Ok') {
      // Refused, rolled back or left half done: the backend's message says which, and the dialog stays open.
      set({
        dialog: { ...dialog, restoring: false, error: result.message || 'Geri yükleme yapılamadı.' },
        undo:
          result.status === 'PartiallyRestored' && result.undoCheckpointId
            ? { sessionId: dialog.sessionId, checkpointId: result.undoCheckpointId }
            : get().undo
      });
      if (result.status !== 'Busy') await refreshAfterRestore(dialog.sessionId);
      return;
    }

    set({
      dialog: null,
      undo: result.undoCheckpointId ? { sessionId: dialog.sessionId, checkpointId: result.undoCheckpointId } : null
    });
    await refreshAfterRestore(dialog.sessionId);
    await get().load(dialog.sessionId);
    if (result.restoredPrompt) useChatStore.getState().insertIntoPrompt(result.restoredPrompt);
    const count = (result.roots ?? []).reduce((n, r) => n + r.files.length, 0);
    showToast(`${count} dosya geri yüklendi.`);
  },

  undoLastRestore: async () => {
    const undo = get().undo;
    if (!undo) return;
    try {
      const result = await checkpointsApi.restore(undo.sessionId, undo.checkpointId, 'files');
      if (result.status !== 'Ok') {
        showToast(result.message || 'Geri yükleme geri alınamadı.');
        return;
      }
      set({ undo: null });
      await refreshAfterRestore(undo.sessionId);
      await get().load(undo.sessionId);
      showToast('Geri yükleme geri alındı; dosyalar önceki durumunda.');
    } catch (err: unknown) {
      showToast(errorMessage(err));
    }
  },

  dismissUndo: () => set({ undo: null })
}));
