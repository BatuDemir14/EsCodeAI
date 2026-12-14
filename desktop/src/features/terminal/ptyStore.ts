import { create } from 'zustand';

/** Id of the read-only tab that shows the agent's `run_terminal` output. It is not a shell session. */
export const AGENT_TAB_ID = 'agent';
/** Same cap as the main process (`maxSessions` in electron/ptyManager.cjs). */
export const MAX_PTY_TABS = 8;
const MAX_TAB_NAME = 40;

export type PtyTabStatus = 'starting' | 'running' | 'exited' | 'failed';

/** One interactive terminal tab; the shell session behind it is owned by the tab's view. */
export interface PtyTab {
  id: string;
  name: string;
  /** Workspace root the shell starts in. */
  rootPath: string;
  rootName: string;
  status: PtyTabStatus;
  exitCode?: number;
  error?: string;
}

export interface PtyTabsState {
  tabs: PtyTab[];
  /** A tab id, `AGENT_TAB_ID`, or '' when nothing is open. */
  activeTabId: string;
  /** Number given to the next tab; never reused, so names stay unique after a tab is closed. */
  nextNumber: number;

  /** Opens a tab in `root` and makes it active. Returns its id, or null at the tab limit. */
  addTab: (root: { name: string; path: string }) => string | null;
  /** Closes a tab; the tab to its left (or the new first one) becomes active. */
  closeTab: (id: string) => void;
  renameTab: (id: string, name: string) => void;
  setActiveTab: (id: string) => void;
  setTabStatus: (id: string, status: PtyTabStatus, detail?: { exitCode?: number; error?: string }) => void;
}

export const usePtyTabsStore = create<PtyTabsState>((set, get) => ({
  tabs: [],
  activeTabId: '',
  nextNumber: 1,

  addTab: (root) => {
    const { tabs, nextNumber } = get();
    if (tabs.length >= MAX_PTY_TABS) return null;
    const tab: PtyTab = {
      id: `pty-${nextNumber}`,
      name: `terminal ${nextNumber}`,
      rootPath: root.path,
      rootName: root.name,
      status: 'starting'
    };
    set({ tabs: [...tabs, tab], activeTabId: tab.id, nextNumber: nextNumber + 1 });
    return tab.id;
  },

  closeTab: (id) => {
    const { tabs, activeTabId } = get();
    const index = tabs.findIndex((t) => t.id === id);
    if (index < 0) return;
    const remaining = tabs.filter((t) => t.id !== id);
    const neighbour = remaining[Math.max(0, index - 1)];
    set({
      tabs: remaining,
      activeTabId: activeTabId === id ? (neighbour?.id ?? AGENT_TAB_ID) : activeTabId
    });
  },

  renameTab: (id, name) => {
    const clean = name.trim().slice(0, MAX_TAB_NAME);
    if (!clean) return;
    set((s) => ({ tabs: s.tabs.map((t) => (t.id === id ? { ...t, name: clean } : t)) }));
  },

  setActiveTab: (id) => {
    if (id === AGENT_TAB_ID || get().tabs.some((t) => t.id === id)) set({ activeTabId: id });
  },

  setTabStatus: (id, status, detail) =>
    set((s) => ({
      tabs: s.tabs.map((t) => (t.id === id ? { ...t, status, exitCode: detail?.exitCode, error: detail?.error } : t))
    }))
}));
