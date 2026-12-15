import type { StoreApi } from 'zustand';
import type { ChatState } from '../store';
import { pickTab, TAB_KEYS, type TabState } from './tabState';

export type ChatSet = StoreApi<ChatState>['setState'];
export type ChatGet = () => ChatState;
type TabUpdate = Partial<ChatState> | ((tab: ChatState) => Partial<ChatState>);

const TAB_KEY_SET: ReadonlySet<string> = new Set(TAB_KEYS);

/** The current state of a tab, or null once it has been closed. */
export function readTab(state: ChatState, tabId: string): TabState | null {
  if (state.activeTabId === tabId) return pickTab(state);
  return state.tabSnapshots[tabId] ?? null;
}

/** The tab that shows the given session, if any. */
export function tabWithSession(state: ChatState, sessionId: string): string | null {
  return state.tabOrder.find((id) => readTab(state, id)?.activeSession?.id === sessionId) ?? null;
}

/**
 * Applies an update to one tab, whether it is shown or not; a closed tab is left alone. The updater sees the
 * store's global fields together with the tab's own, so the pure stream reducer can be used unchanged: the
 * tab's fields of the result go to the tab, everything else (the token total, the session list) to the store.
 */
export function patchTab(set: ChatSet, tabId: string, update: TabUpdate): void {
  set((s) => {
    if (s.activeTabId === tabId) return typeof update === 'function' ? update(s) : update;
    const snapshot = s.tabSnapshots[tabId];
    if (!snapshot) return {};
    const view = { ...s, ...snapshot } as ChatState;
    const changes = typeof update === 'function' ? update(view) : update;
    const tabChanges: Record<string, unknown> = {};
    const globalChanges: Record<string, unknown> = {};
    for (const [key, value] of Object.entries(changes)) {
      if (TAB_KEY_SET.has(key)) tabChanges[key] = value;
      else if (key !== 'tabSnapshots' && key !== 'activeTabId' && key !== 'tabOrder') globalChanges[key] = value;
    }
    return {
      ...(globalChanges as Partial<ChatState>),
      tabSnapshots: { ...s.tabSnapshots, [tabId]: { ...snapshot, ...(tabChanges as Partial<TabState>) } }
    };
  });
}

/** True while a turn runs in any tab, shown or not (e.g. an app update must not cut it off). */
export function anyTabStreaming(state: ChatState): boolean {
  return state.isStreaming || Object.values(state.tabSnapshots).some((tab) => tab.isStreaming);
}
