import React from 'react';
import { PanelLeftClose } from 'lucide-react';
import { useLayoutStore } from '../../app/layoutStore';

interface SidebarPanelProps {
  title: string;
  /** Extra header buttons rendered before the collapse button. */
  headerActions?: React.ReactNode;
  children: React.ReactNode;
}

/** Frame shared by every left sidebar panel: sized container, header and collapse button. */
export const SidebarPanel: React.FC<SidebarPanelProps> = ({ title, headerActions, children }) => {
  const width = useLayoutStore((s) => s.sidebarWidth);
  const collapse = () => useLayoutStore.getState().setShowSidebar(false);
  const collapseButton = (
    <button
      className="icon-btn"
      title="Daralt / Gizle (Sol Panel)"
      aria-label="Daralt / Gizle (Sol Panel)"
      onClick={collapse}
    >
      <PanelLeftClose size={14} />
    </button>
  );

  return (
    <div className="sidebar-pane" style={{ width }}>
      <div className="pane-header">
        <span>{title}</span>
        {headerActions ? (
          <div style={{ display: 'flex', gap: 2 }}>
            {headerActions}
            {collapseButton}
          </div>
        ) : (
          collapseButton
        )}
      </div>
      {children}
    </div>
  );
};
