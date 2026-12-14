import React, { useState } from 'react';
import { usePaneResize } from '../../../app/hooks/usePaneResize';
import { DEFAULT_DOCK_HEIGHT } from '../../../app/layoutMath';
import { useLayoutStore } from '../../../app/layoutStore';
import { ProblemsPanel } from '../../diagnostics/components/ProblemsPanel';
import { PendingDiffsPanel } from '../../editor/components/PendingDiffsPanel';
import { usePtyMode } from '../usePtyMode';
import { AuditLogPanel } from './AuditLogPanel';
import { CollapsedDockBar } from './CollapsedDockBar';
import { DockTabs } from './DockTabs';
import { PtyTerminalPanel } from './PtyTerminalPanel';
import { TerminalPanel } from './TerminalPanel';

/** Bottom dock: terminal, pending review list, problems and security audit log (or a collapsed bar). */
export const BottomDock: React.FC = () => {
  const showBottomDock = useLayoutStore((s) => s.showBottomDock);
  const bottomDockHeight = useLayoutStore((s) => s.bottomDockHeight);
  const isResizing = useLayoutStore((s) => s.activeDragTarget === 'dock');
  const startResize = usePaneResize();
  const dockTab = useLayoutStore((s) => s.dockTab);
  const setDockTab = useLayoutStore((s) => s.setDockTab);
  const [selectedTerminalText, setSelectedTerminalText] = useState('');
  // Interactive (PTY) terminal in Electron; the single-command panel in a plain browser or without node-pty.
  const terminalMode = usePtyMode();

  if (!showBottomDock && terminalMode !== 'pty') {
    return <CollapsedDockBar setDockTab={setDockTab} />;
  }

  // With interactive terminals the dock stays mounted (hidden) while collapsed, so the shells keep running.
  return (
    <>
      {showBottomDock ? (
        // Mouse-only drag handle; the dock is also resizable from the maximise button in its header.
        // eslint-disable-next-line jsx-a11y/no-static-element-interactions
        <div
          className={`pane-resizer-y ${isResizing ? 'dragging' : ''}`}
          onMouseDown={(e) => startResize('dock', e)}
          onDoubleClick={() => useLayoutStore.getState().setBottomDockHeight(DEFAULT_DOCK_HEIGHT)}
          title="Sürükleyerek Terminal yüksekliğini ayarla (Sıfırlamak için çift tıkla)"
        />
      ) : (
        <CollapsedDockBar setDockTab={setDockTab} />
      )}
      <div className="bottom-dock" style={{ height: bottomDockHeight, display: showBottomDock ? undefined : 'none' }}>
        <DockTabs
          dockTab={dockTab}
          setDockTab={setDockTab}
          selectedTerminalText={selectedTerminalText}
          setSelectedTerminalText={setSelectedTerminalText}
          terminalMode={terminalMode}
        />
        {terminalMode === 'pty' && (
          <PtyTerminalPanel visible={showBottomDock && dockTab === 'terminal'} onSelectText={setSelectedTerminalText} />
        )}
        {terminalMode === 'legacy' && dockTab === 'terminal' && (
          <TerminalPanel onSelectText={setSelectedTerminalText} />
        )}
        {dockTab === 'diffs' && <PendingDiffsPanel />}
        {dockTab === 'audit' && <AuditLogPanel />}
        {dockTab === 'problems' && <ProblemsPanel />}
      </div>
    </>
  );
};
