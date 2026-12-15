import React, { lazy, Suspense } from 'react';
import { AgentChatPane } from '../features/chat/components/AgentChatPane';
import { useCodeGraphStore } from '../features/codeGraph/store';
import { useDiagnosticsSync } from '../features/diagnostics/useDiagnosticsSync';
import { CollapsedChatStrip } from '../features/chat/components/CollapsedChatStrip';
import { useQueueDrain } from '../features/chat/hooks/useQueueDrain';
import { useChatShortcuts } from '../features/chat/shortcuts/useChatShortcuts';
import { EditorPane } from '../features/editor/components/EditorPane';
import { FolderBrowserModal } from '../features/settings/components/FolderBrowserModal';
import { SettingsUnavailable } from '../features/settings/components/SettingsUnavailable';
import { useSettingsStore } from '../features/settings/store';
import { UpdateBanner } from '../features/updates/UpdateBanner';
import { ActivityBar } from './components/ActivityBar';
import { PaneResizer } from './components/PaneResizer';
import { QuickOpenPalette } from './components/QuickOpenPalette';
import { SidebarPane } from './components/SidebarPane';
import { StatusBar } from './components/StatusBar';
import { TopBar } from './components/TopBar';
import { useBootstrap } from './hooks/useBootstrap';
import { useLayoutStore } from './layoutStore';

// The settings dialog is only needed on demand, so it is split into its own chunk.
const SettingsModal = lazy(() => import('../features/settings/components/SettingsModal'));
// So is the code graph view: its drawing code is not part of the first load.
const CodeGraphView = lazy(() => import('../features/codeGraph/components/CodeGraphView'));

/** IDE shell: top bar, activity bar, sidebar, editor, chat pane, status bar and global dialogs. */
export const App: React.FC = () => {
  useBootstrap();
  useQueueDrain();
  useChatShortcuts();
  useDiagnosticsSync();

  const settings = useSettingsStore((s) => s.settings);
  const showSidebar = useLayoutStore((s) => s.showSidebar);
  const showChatPane = useLayoutStore((s) => s.showChatPane);
  const settingsModalCat = useLayoutStore((s) => s.settingsModalCat);
  const showFolderBrowser = useLayoutStore((s) => s.showFolderBrowser);
  const showCodeGraph = useCodeGraphStore((s) => s.isOpen);

  return (
    <div className="ide-shell" data-theme={settings?.theme ?? 'dark'}>
      <TopBar />

      <div className="ide-main">
        <ActivityBar />

        {showSidebar && (
          <>
            <SidebarPane />
            <PaneResizer target="sidebar" />
          </>
        )}

        <EditorPane />

        {showChatPane ? (
          <>
            <PaneResizer target="chat" />
            <AgentChatPane />
          </>
        ) : (
          <CollapsedChatStrip />
        )}
      </div>

      {(settings?.showStatusBar ?? true) && <StatusBar />}

      {settingsModalCat && settings && (
        <Suspense fallback={null}>
          <SettingsModal
            initialCategory={settingsModalCat}
            settings={settings}
            onClose={() => useLayoutStore.getState().closeSettings()}
          />
        </Suspense>
      )}

      {settingsModalCat && !settings && (
        <SettingsUnavailable onClose={() => useLayoutStore.getState().closeSettings()} />
      )}

      {showCodeGraph && (
        <Suspense fallback={null}>
          <CodeGraphView />
        </Suspense>
      )}

      {showFolderBrowser && <FolderBrowserModal />}

      <QuickOpenPalette />
      <UpdateBanner />
    </div>
  );
};
