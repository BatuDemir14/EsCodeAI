import React from 'react';
import { ChevronUp, CircleAlert, FileDiff, ShieldAlert, Terminal as TerminalIcon } from 'lucide-react';
import { useLayoutStore } from '../../../app/layoutStore';
import { useProblemCounts } from '../../diagnostics/hooks';
import { useEditorStore } from '../../editor/store';
import { useWorkspaceStore } from '../../explorer/store';
import type { DockTab } from '../types';

/** Thin bar shown instead of the bottom dock while it is collapsed. */
export const CollapsedDockBar: React.FC<{ setDockTab: (tab: DockTab) => void }> = ({ setDockTab }) => {
  const pendingDiffs = useEditorStore((s) => s.pendingDiffs);
  const auditLogs = useWorkspaceStore((s) => s.auditLogs);
  const problems = useProblemCounts();
  const layout = useLayoutStore.getState();

  return (
    <div className="collapsed-dock-bar">
      <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
        <button
          className="menu-btn"
          style={{ padding: '2px 6px', fontSize: 11.5 }}
          onClick={() => {
            setDockTab('terminal');
            layout.toggleBottomDock();
          }}
        >
          <TerminalIcon size={12} /> Terminal
        </button>
        <button
          className="menu-btn"
          style={{ padding: '2px 6px', fontSize: 11.5 }}
          onClick={() => {
            setDockTab('diffs');
            layout.toggleBottomDock();
          }}
        >
          <FileDiff size={12} /> Pending Review ({pendingDiffs.length})
        </button>
        <button
          className="menu-btn"
          style={{ padding: '2px 6px', fontSize: 11.5 }}
          onClick={() => {
            setDockTab('audit');
            layout.toggleBottomDock();
          }}
        >
          <ShieldAlert size={12} /> Audit ({auditLogs.length})
        </button>
        <button
          className="menu-btn"
          style={{ padding: '2px 6px', fontSize: 11.5 }}
          onClick={() => {
            setDockTab('problems');
            layout.toggleBottomDock();
          }}
        >
          <CircleAlert size={12} /> Sorunlar ({problems.errors + problems.warnings})
        </button>
      </div>
      <button
        className="icon-btn"
        onClick={layout.toggleBottomDock}
        title="Terminali Genişlet"
        aria-label="Terminali Genişlet"
      >
        <ChevronUp size={14} />
      </button>
    </div>
  );
};
