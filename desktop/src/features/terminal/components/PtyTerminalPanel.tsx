import React, { Suspense, lazy, useEffect, useRef } from 'react';
import { useWorkspaceRoots } from '../../explorer/store';
import { AGENT_TAB_ID, usePtyTabsStore } from '../ptyStore';
import { AgentTerminalView } from './AgentTerminalView';

// xterm.js is only needed once a terminal is shown; keep it out of the start-up bundle.
const XtermView = lazy(() => import('./XtermView'));

interface PtyTerminalPanelProps {
  /** False while the dock is collapsed or shows another tab; the shells keep running. */
  visible: boolean;
  onSelectText: (text: string) => void;
}

/** Body of the interactive terminal: one emulator per tab (all kept alive) plus the read-only Agent tab. */
export const PtyTerminalPanel: React.FC<PtyTerminalPanelProps> = ({ visible, onSelectText }) => {
  const tabs = usePtyTabsStore((s) => s.tabs);
  const activeTabId = usePtyTabsStore((s) => s.activeTabId);
  const roots = useWorkspaceRoots();
  const openedFirst = useRef(false);
  const firstRoot = roots[0];

  // The first terminal opens by itself once a folder is open; after that the user decides.
  useEffect(() => {
    if (openedFirst.current || !firstRoot) return;
    openedFirst.current = true;
    const store = usePtyTabsStore.getState();
    if (store.tabs.length === 0) store.addTab(firstRoot);
  }, [firstRoot]);

  return (
    <div className="pty-panel" style={{ display: visible ? undefined : 'none' }}>
      {tabs.map((tab) => {
        const shown = visible && tab.id === activeTabId;
        return (
          <div
            key={tab.id}
            role="tabpanel"
            aria-label={tab.name}
            className="pty-pane"
            style={{ display: tab.id === activeTabId ? undefined : 'none' }}
          >
            <Suspense fallback={<div className="pty-placeholder">Terminal yükleniyor…</div>}>
              <XtermView tabId={tab.id} cwd={tab.rootPath} visible={shown} onSelectText={onSelectText} />
            </Suspense>
          </div>
        );
      })}
      {activeTabId === AGENT_TAB_ID && (
        <div role="tabpanel" aria-label="Agent" className="pty-pane">
          <AgentTerminalView onSelectText={onSelectText} />
        </div>
      )}
      {activeTabId !== AGENT_TAB_ID && tabs.length === 0 && (
        <div className="pty-placeholder">
          {firstRoot
            ? 'Açık terminal yok. Yeni bir terminal için + düğmesini kullanın.'
            : 'Terminal açmak için önce bir klasör açın.'}
        </div>
      )}
    </div>
  );
};
