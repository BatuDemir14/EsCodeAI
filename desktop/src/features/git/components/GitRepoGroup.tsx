import React from 'react';
import { ChevronDown, ChevronRight, GitBranch } from 'lucide-react';
import { useDraftState } from '../../../shared/hooks/useDraftState';
import type { GitRootStatus } from '../../../types/api';
import { useGitStore } from '../store';
import { GitBranchBar } from './GitBranchBar';
import { GitChangeLists } from './GitChangeLists';
import { GitCommitBox } from './GitCommitBox';

/** "Not a repository" card with the action that turns the folder into one. */
export const GitNotARepo: React.FC<{ rootPath?: string; message: string }> = ({ rootPath, message }) => (
  <div className="setting-card">
    <div style={{ color: 'var(--text-secondary)' }}>{message}</div>
    <button className="btn btn-primary" onClick={() => void useGitStore.getState().init(rootPath)}>
      <GitBranch size={13} /> Initialize Git Repository
    </button>
  </div>
);

/** Branch, commit box and change lists of one repository. */
export const GitRepoBody: React.FC<{ repo: GitRootStatus }> = ({ repo }) => (
  <>
    <GitBranchBar repo={repo} />
    <GitCommitBox repo={repo} />
    <GitChangeLists repo={repo} />
  </>
);

/** One workspace root in the source control panel: a collapsible header with its own Git state below it. */
export const GitRepoGroup: React.FC<{ repo: GitRootStatus }> = ({ repo }) => {
  const [collapsed, setCollapsed] = useDraftState(`git.groupCollapsed:${repo.rootId}`, false);
  const bodyId = `git-repo-${repo.rootId}`;

  return (
    <section className="git-repo-group" aria-label={`Repository ${repo.rootName}`}>
      <button
        type="button"
        className="git-repo-header"
        aria-expanded={!collapsed}
        aria-controls={bodyId}
        title={repo.rootPath}
        onClick={() => setCollapsed((v) => !v)}
      >
        {collapsed ? <ChevronRight size={13} /> : <ChevronDown size={13} />}
        <span className="git-repo-name">{repo.rootName}</span>
        {repo.isRepo ? (
          <>
            <span className="root-branch">
              <GitBranch size={11} /> {repo.branch}
            </span>
            {repo.changes.length > 0 && <span className="git-repo-count">{repo.changes.length}</span>}
          </>
        ) : (
          <span className="root-branch muted">Git reposu değil</span>
        )}
      </button>
      {!collapsed && (
        <div id={bodyId} className="git-repo-body">
          {repo.isRepo ? (
            <GitRepoBody repo={repo} />
          ) : (
            <GitNotARepo
              rootPath={repo.rootPath}
              message="Git reposu değil: bu klasör bir Git deposu olarak izlenmiyor."
            />
          )}
        </div>
      )}
    </section>
  );
};
