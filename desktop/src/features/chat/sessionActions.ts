import { useLayoutStore } from '../../app/layoutStore';
import { apiClient } from '../../services/apiClient';
import { errorMessage } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';
import type { ChatSession } from '../../types/api';
import { useWorkspaceStore } from '../explorer/store';
import { defaultPermissionMode, normalizePermissionMode } from './permissionModes';
import type { ChatState } from './store';
import { patchTab, type ChatGet, type ChatSet } from './tabs/tabAccess';
import { freshTab } from './tabs/tabState';
import { workspaceKey } from './tabs/workspaceGate';

export type SessionActions = Pick<ChatState, 'renameSession' | 'togglePinned' | 'forkFromMessage'>;

/** Pinned sessions first, then the most recently active: the order the backend lists them in. */
export function sortSessions(sessions: ChatSession[]): ChatSession[] {
  return [...sessions].sort(
    (a, b) => Number(!!b.isPinned) - Number(!!a.isPinned) || b.updatedAtUtc.localeCompare(a.updatedAtUtc)
  );
}

/** Applies `change` to the session in the list and in every tab that shows it. */
function updateSession(set: ChatSet, get: ChatGet, id: string, change: Partial<ChatSession>): void {
  set((s) => ({ sessions: sortSessions(s.sessions.map((x) => (x.id === id ? { ...x, ...change } : x))) }));
  for (const tabId of get().tabOrder) {
    patchTab(set, tabId, (s) =>
      s.activeSession?.id === id ? { activeSession: { ...s.activeSession, ...change } } : {}
    );
  }
}

/** Rename, pin and fork of chat sessions (issue #60). */
export function createSessionActions(set: ChatSet, get: ChatGet): SessionActions {
  return {
    renameSession: async (id, title) => {
      const trimmed = title.trim();
      if (!trimmed) return false;
      try {
        await apiClient.renameChatSession(id, trimmed);
        updateSession(set, get, id, { title: trimmed });
        return true;
      } catch (err: unknown) {
        showToast(`Sohbet yeniden adlandırılamadı: ${errorMessage(err)}`);
        return false;
      }
    },

    togglePinned: async (id) => {
      const session = get().sessions.find((s) => s.id === id) ?? get().activeSession;
      const pinned = !session?.isPinned;
      try {
        await apiClient.setChatSessionPinned(id, pinned);
        updateSession(set, get, id, { isPinned: pinned });
      } catch (err: unknown) {
        showToast(`Sohbet sabitlenemedi: ${errorMessage(err)}`);
      }
    },

    forkFromMessage: async (messageId) => {
      const source = get().activeSession;
      if (!source || get().isStreaming) return;
      try {
        const result = await apiClient.forkChatSession(source.id, messageId);
        const fork = result.session;
        if (result.status !== 'Forked' || !fork) {
          showToast('Bu mesajdan dallanılamadı.');
          return;
        }
        const tab = freshTab(
          fork.activeModeId || 'agent',
          normalizePermissionMode(fork.permissionMode ?? defaultPermissionMode())
        );
        get().openTab();
        set({ ...tab, activeSession: fork, workspaceKey: workspaceKey(useWorkspaceStore.getState()) });
        useLayoutStore.getState().setShowChatPane(true);
        // The user message the fork starts at goes to the new tab's composer, to edit and send again.
        if (result.prompt) set({ externalPromptInsert: result.prompt });
        showToast('Yeni dal açıldı. Dosyalar geri alınmadı; çalışma alanı olduğu gibi duruyor.');
        try {
          set({ sessions: await useWorkspaceStore.getState().listChatSessions() });
        } catch {
          // The list refreshes with the next turn.
        }
      } catch (err: unknown) {
        showToast(`Dallanma yapılamadı: ${errorMessage(err)}`);
      }
    }
  };
}
