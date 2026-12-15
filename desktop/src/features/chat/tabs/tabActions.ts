import { defaultPermissionMode } from '../permissionModes';
import { useSettingsStore } from '../../settings/store';
import type { ChatState } from '../store';
import { abortTab, startWaitingTurns } from '../turnRunner';
import { readTab, type ChatGet, type ChatSet } from './tabAccess';
import { freshTab, newTabId, pickTab, type TabState } from './tabState';

export type TabActions = Pick<
  ChatState,
  'openTab' | 'activateTab' | 'closeTab' | 'cycleTab' | 'newChatTab' | 'cancelWaitingTurn' | 'resetForWorkspace'
>;

/** A new, empty tab in the default work and permission modes. */
export function defaultTab(): TabState {
  const modeId = useSettingsStore.getState().settings?.defaultModeId || 'agent';
  return freshTab(modeId, defaultPermissionMode());
}

/** True for a tab that shows nothing yet, so a "new chat" can reuse it. */
export function isEmptyTab(tab: TabState | null): boolean {
  return !!tab && !tab.activeSession && !tab.isStreaming && !tab.waitingTurn && tab.queuedPrompts.length === 0;
}

/** Shows `id`: the shown tab's fields move into its snapshot and the target's move to the top level. */
function activate(s: ChatState, id: string): Partial<ChatState> {
  if (s.activeTabId === id) return {};
  const target = s.tabSnapshots[id];
  if (!target) return {};
  const snapshots = { ...s.tabSnapshots, [s.activeTabId]: pickTab(s) };
  delete snapshots[id];
  return { ...target, activeTabId: id, tabSnapshots: snapshots };
}

/** Chat tabs (issue #60): several chats open at once; a turn keeps streaming in a tab that is not shown. */
export function createTabActions(set: ChatSet, get: ChatGet): TabActions {
  const openTab = (tab: TabState = defaultTab()): string => {
    const id = newTabId();
    set((s) => {
      const at = s.tabOrder.indexOf(s.activeTabId) + 1;
      const order = [...s.tabOrder.slice(0, at), id, ...s.tabOrder.slice(at)];
      const withNew = { ...s, tabOrder: order, tabSnapshots: { ...s.tabSnapshots, [id]: tab } };
      return { tabOrder: order, ...activate(withNew, id) };
    });
    return id;
  };

  return {
    openTab: () => openTab(),

    activateTab: (id) => set((s) => activate(s, id)),

    closeTab: (id) => {
      const state = get();
      if (!state.tabOrder.includes(id)) return;
      abortTab(id);
      if (state.tabOrder.length === 1) {
        // The last tab is never removed: an empty one takes its place (under a new id, so the stopped
        // turn's last updates go nowhere).
        const fresh = newTabId();
        set({ ...defaultTab(), activeTabId: fresh, tabOrder: [fresh], tabSnapshots: {} });
        startWaitingTurns(set, get);
        return;
      }
      set((s) => {
        const index = s.tabOrder.indexOf(id);
        const order = s.tabOrder.filter((t) => t !== id);
        const shown = s.activeTabId === id ? activate(s, order[Math.min(index, order.length - 1)]) : {};
        const snapshots = { ...(shown.tabSnapshots ?? s.tabSnapshots) };
        delete snapshots[id];
        return { ...shown, tabOrder: order, tabSnapshots: snapshots };
      });
      startWaitingTurns(set, get);
    },

    cycleTab: (step) => {
      const { tabOrder, activeTabId } = get();
      if (tabOrder.length < 2) return;
      const index = tabOrder.indexOf(activeTabId);
      const next = tabOrder[(index + step + tabOrder.length) % tabOrder.length];
      set((s) => activate(s, next));
    },

    newChatTab: () => {
      const state = get();
      if (isEmptyTab(readTab(state, state.activeTabId))) return state.activeTabId;
      const empty = state.tabOrder.find((id) => isEmptyTab(readTab(state, id)));
      if (empty) {
        set((s) => activate(s, empty));
        return empty;
      }
      return openTab();
    },

    cancelWaitingTurn: () => set({ waitingTurn: null }),

    resetForWorkspace: (sessions) => {
      // Tabs of the previous workspace close; a tab whose turn is still running stays until the user closes it
      // (it cannot send again: its chat belongs to the other workspace). Waiting turns are dropped.
      set((s) => {
        const busy = s.tabOrder.filter((id) => !!readTab(s, id)?.isStreaming);
        const id = newTabId();
        const snapshots: Record<string, TabState> = {};
        for (const tabId of busy) snapshots[tabId] = { ...readTab(s, tabId)!, waitingTurn: null, queuedPrompts: [] };
        return { ...defaultTab(), sessions, activeTabId: id, tabOrder: [...busy, id], tabSnapshots: snapshots };
      });
    }
  };
}
