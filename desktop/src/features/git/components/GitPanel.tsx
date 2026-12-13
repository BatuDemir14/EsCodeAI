import React from 'react';
import { GitBranch, RefreshCw } from 'lucide-react';
import { SidebarPanel } from '../../../shared/ui/SidebarPanel';
import { useWorkspaceStore } from '../../explorer/store';
import { useGitStore } from '../store';
import { GitBranchBar } from './GitBranchBar';
import { GitChangeLists } from './GitChangeLists';
import { GitCommitBox } from './GitCommitBox';

export const GitPanel: React.FC = () => {
  const gs = useGitStore((s) => s.gitStatus);
  const git = useGitStore.getState();
  const refreshWorkspace = () => void useWorkspaceStore.getState().refresh();

  return (
    <SidebarPanel
      title="Source Control (Git)"
      headerActions={
        <button className="icon-btn" onClick={refreshWorkspace} title="Refresh Git" aria-label="Refresh Git">
          <RefreshCw size={14} />
        </button>
      }
    >
      <div className="sidebar-body" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
        {!gs?.isGitRepo ? (
          <div className="setting-card">
            <div style={{ color: 'var(--text-secondary)' }}>Current folder is not a Git repository.</div>
            <button className="btn btn-primary" onClick={git.init}>
              <GitBranch size={13} /> Initialize Git Repository
            </button>
          </div>
        ) : (
          <>
            <GitBranchBar gs={gs} />
            <GitCommitBox gs={gs} />
            <GitChangeLists gs={gs} />
          </>
        )}
      </div>
    </SidebarPanel>
  );
};
