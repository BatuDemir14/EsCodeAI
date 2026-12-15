import { create } from 'zustand';
import type { SettingsCategory } from '../features/settings/types';
import type { DockTab } from '../features/terminal/types';
import { readJson, writeJson } from '../shared/helpers/storage';
import {
  DEFAULT_CHAT_WIDTH,
  DEFAULT_DOCK_HEIGHT,
  DEFAULT_SIDEBAR_WIDTH,
  maximizedDockTarget,
  wideChatTarget
} from './layoutMath';

export const LAYOUT_STORAGE_KEY = 'escode.layout.v1';

export type SidebarTab = 'explorer' | 'search' | 'git' | 'customize' | 'agents';
export type DragTarget = 'sidebar' | 'chat' | 'dock';

interface PersistedLayout {
  showSidebar: boolean;
  showChatPane: boolean;
  showBottomDock: boolean;
  sidebarWidth: number;
  chatWidth: number;
  bottomDockHeight: number;
}

export interface LayoutState extends PersistedLayout {
  sidebarTab: SidebarTab;
  /** View shown in the bottom dock. */
  dockTab: DockTab;
  activeDragTarget: DragTarget | null;
  settingsModalCat: SettingsCategory | null;
  /** Part of the settings to open expanded (e.g. the model price fields from the chat header). */
  settingsFocus: 'prices' | null;
  showFolderBrowser: boolean;
  prevChatWidth: number;
  prevDockHeight: number;

  /** Activity-bar behaviour: clicking the active tab hides the sidebar, otherwise switches and shows it. */
  activateSidebarTab: (tab: SidebarTab) => void;
  setShowSidebar: (show: boolean) => void;
  toggleSidebar: () => void;
  setShowChatPane: (show: boolean) => void;
  toggleChatPane: () => void;
  toggleBottomDock: () => void;
  setDockTab: (tab: DockTab) => void;
  /** Shows the bottom dock (expanded) on the given view. */
  showDockTab: (tab: DockTab) => void;
  setSidebarWidth: (width: number) => void;
  setChatWidth: (width: number) => void;
  setBottomDockHeight: (height: number) => void;
  setActiveDragTarget: (target: DragTarget | null) => void;
  toggleChatWide: () => void;
  toggleDockMaximized: () => void;
  openSettings: (category: SettingsCategory, focus?: 'prices') => void;
  closeSettings: () => void;
  setShowFolderBrowser: (show: boolean) => void;
}

function loadPersistedLayout(): PersistedLayout {
  const saved = readJson<Partial<PersistedLayout>>(LAYOUT_STORAGE_KEY, {}) ?? {};
  return {
    showSidebar: saved.showSidebar ?? true,
    showChatPane: saved.showChatPane ?? true,
    showBottomDock: saved.showBottomDock ?? true,
    sidebarWidth: saved.sidebarWidth ?? DEFAULT_SIDEBAR_WIDTH,
    chatWidth: saved.chatWidth ?? DEFAULT_CHAT_WIDTH,
    bottomDockHeight: saved.bottomDockHeight ?? DEFAULT_DOCK_HEIGHT
  };
}

export const useLayoutStore = create<LayoutState>((set, get) => ({
  ...loadPersistedLayout(),
  sidebarTab: 'explorer',
  dockTab: 'terminal',
  activeDragTarget: null,
  settingsModalCat: null,
  settingsFocus: null,
  showFolderBrowser: false,
  prevChatWidth: DEFAULT_CHAT_WIDTH,
  prevDockHeight: DEFAULT_DOCK_HEIGHT,

  activateSidebarTab: (tab) => {
    const { showSidebar, sidebarTab } = get();
    if (showSidebar && sidebarTab === tab) {
      set({ showSidebar: false });
    } else {
      set({ sidebarTab: tab, showSidebar: true });
    }
  },
  setShowSidebar: (showSidebar) => set({ showSidebar }),
  toggleSidebar: () => set((s) => ({ showSidebar: !s.showSidebar })),
  setShowChatPane: (showChatPane) => set({ showChatPane }),
  toggleChatPane: () => set((s) => ({ showChatPane: !s.showChatPane })),
  toggleBottomDock: () => set((s) => ({ showBottomDock: !s.showBottomDock })),
  setDockTab: (dockTab) => set({ dockTab }),
  showDockTab: (dockTab) => set({ dockTab, showBottomDock: true }),
  setSidebarWidth: (sidebarWidth) => set({ sidebarWidth }),
  setChatWidth: (chatWidth) => set({ chatWidth }),
  setBottomDockHeight: (bottomDockHeight) => set({ bottomDockHeight }),
  setActiveDragTarget: (activeDragTarget) => set({ activeDragTarget }),

  toggleChatWide: () => {
    const { chatWidth, prevChatWidth } = get();
    if (chatWidth >= 600) {
      set({ chatWidth: prevChatWidth || DEFAULT_CHAT_WIDTH });
    } else {
      set({ prevChatWidth: chatWidth, chatWidth: wideChatTarget(window.innerWidth) });
    }
  },
  toggleDockMaximized: () => {
    const { bottomDockHeight, prevDockHeight } = get();
    const maxTarget = maximizedDockTarget(window.innerHeight);
    if (bottomDockHeight >= maxTarget - 30) {
      set({ bottomDockHeight: prevDockHeight || DEFAULT_DOCK_HEIGHT });
    } else {
      set({ prevDockHeight: bottomDockHeight, bottomDockHeight: maxTarget });
    }
  },

  openSettings: (settingsModalCat, focus) => set({ settingsModalCat, settingsFocus: focus ?? null }),
  closeSettings: () => set({ settingsModalCat: null, settingsFocus: null }),
  setShowFolderBrowser: (showFolderBrowser) => set({ showFolderBrowser })
}));

useLayoutStore.subscribe((s) => {
  writeJson(LAYOUT_STORAGE_KEY, {
    showSidebar: s.showSidebar,
    showChatPane: s.showChatPane,
    showBottomDock: s.showBottomDock,
    sidebarWidth: s.sidebarWidth,
    chatWidth: s.chatWidth,
    bottomDockHeight: s.bottomDockHeight
  });
});
