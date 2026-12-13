import React from 'react';
import { FilePlus, FolderOpen, FolderPlus, RefreshCw } from 'lucide-react';
import { SidebarPanel } from '../../../shared/ui/SidebarPanel';
import { useExplorerTree } from '../hooks/useExplorerTree';
import { useWorkspaceStore } from '../store';
import { ExplorerContextMenu } from './ExplorerContextMenu';
import { TreeNodeItem } from './TreeNodeItem';

export const ExplorerPanel: React.FC = () => {
  const workspacePath = useWorkspaceStore((s) => s.workspacePath);
  const tree = useWorkspaceStore((s) => s.tree);
  const openFolderPicker = useWorkspaceStore((s) => s.openFolderPicker);
  const refresh = useWorkspaceStore((s) => s.refresh);
  const explorer = useExplorerTree();
  const { controller, selectedFolderRel, ctxMenu } = explorer;

  return (
    <SidebarPanel
      title="Explorer"
      headerActions={
        <>
          <button
            className="icon-btn"
            title={selectedFolderRel ? `New File in '${selectedFolderRel}'` : 'New File'}
            aria-label={selectedFolderRel ? `New File in '${selectedFolderRel}'` : 'New File'}
            onClick={() => explorer.startCreate(selectedFolderRel, 'file')}
          >
            <FilePlus size={14} />
          </button>
          <button
            className="icon-btn"
            title={selectedFolderRel ? `New Folder in '${selectedFolderRel}'` : 'New Folder'}
            aria-label={selectedFolderRel ? `New Folder in '${selectedFolderRel}'` : 'New Folder'}
            onClick={() => explorer.startCreate(selectedFolderRel, 'folder')}
          >
            <FolderPlus size={14} />
          </button>
          <button
            className="icon-btn"
            title="Open Workspace Folder"
            aria-label="Open Workspace Folder"
            onClick={openFolderPicker}
          >
            <FolderOpen size={14} />
          </button>
          <button className="icon-btn" title="Refresh" aria-label="Refresh" onClick={() => void refresh()}>
            <RefreshCw size={14} />
          </button>
        </>
      }
    >
      <div
        className="sidebar-body"
        role="tree"
        tabIndex={-1}
        aria-label="Workspace files"
        onClick={(e) => {
          if (e.target === e.currentTarget) explorer.clearSelection();
        }}
        onKeyDown={(e) => {
          if (e.key === 'Escape' && e.target === e.currentTarget) explorer.clearSelection();
        }}
        onContextMenu={(e) => {
          if (e.target === e.currentTarget && tree) explorer.openRootContextMenu(e, tree);
        }}
      >
        {!workspacePath ? (
          <div style={{ padding: 14, color: 'var(--text-muted)', textAlign: 'center' }}>
            <p>No workspace opened.</p>
            <button className="btn btn-primary" onClick={openFolderPicker}>
              <FolderOpen size={13} /> Open Folder
            </button>
          </div>
        ) : tree ? (
          <TreeNodeItem node={tree} depth={0} ctl={controller} />
        ) : (
          <div style={{ padding: 12, color: 'var(--text-muted)' }}>Loading workspace tree...</div>
        )}
      </div>

      {ctxMenu && (
        <ExplorerContextMenu
          menu={ctxMenu}
          onClose={explorer.closeContextMenu}
          onCreate={explorer.startCreate}
          onAddPathToChat={controller.onAddPathToChat}
          onRename={explorer.startRename}
          onDeletePath={controller.onDeletePath}
        />
      )}
    </SidebarPanel>
  );
};
