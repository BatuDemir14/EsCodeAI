import React from 'react';
import { RefreshCw } from 'lucide-react';
import { SidebarPanel } from '../../../shared/ui/SidebarPanel';
import { useWorkspaceStore } from '../../explorer/store';
import { useGitStore } from '../store';
import { GitErrorDialog } from './GitErrorDialog';
import { GitNotARepo, GitRepoBody, GitRepoGroup } from './GitRepoGroup';

/** Source control: one repository for a single folder, one group per root for a multi-root workspace. */
export const GitPanel: React.FC = () => {
  const repos = useGitStore((s) => s.repos);
  const refreshWorkspace = () => void useWorkspaceStore.getState().refresh();
  const only = repos.length === 1 ? repos[0] : null;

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
        {repos.length > 1 ? (
          repos.map((repo) => <GitRepoGroup key={repo.rootId || repo.rootPath} repo={repo} />)
        ) : only?.isRepo ? (
          <GitRepoBody repo={only} />
        ) : (
          <GitNotARepo rootPath={only?.rootPath} message="Current folder is not a Git repository." />
        )}
      </div>
      <GitErrorDialog />
    </SidebarPanel>
  );
};
