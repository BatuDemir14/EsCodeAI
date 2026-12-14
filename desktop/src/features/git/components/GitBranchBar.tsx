import React from 'react';
import type { GitRootStatus } from '../../../types/api';
import { useGitStore } from '../store';
import { GitBranch, Plus } from 'lucide-react';
import { useDraftState } from '../../../shared/hooks/useDraftState';

export const GitBranchBar: React.FC<{ repo: GitRootStatus }> = ({ repo }) => {
  const git = useGitStore.getState();
  const [newBranchName, setNewBranchName] = useDraftState(`git.newBranchName:${repo.rootId}`, '');
  const [showNewBranch, setShowNewBranch] = useDraftState(`git.showNewBranch:${repo.rootId}`, false);

  return (
    <>
      <div style={{ display: 'flex', gap: 5, alignItems: 'center' }}>
        <GitBranch size={14} color="var(--accent)" />
        <select
          className="select-field"
          style={{ flex: 1 }}
          aria-label={`Branch of ${repo.rootName}`}
          value={repo.branch}
          onChange={(e) => git.checkout(e.target.value, false, repo.rootPath)}
        >
          {!repo.branches.includes(repo.branch) && <option value={repo.branch}>{repo.branch || 'main'}</option>}
          {repo.branches.map((b) => (
            <option key={b} value={b}>
              {b}
            </option>
          ))}
        </select>
        <button className="btn" title="New Branch" aria-label="New Branch" onClick={() => setShowNewBranch((s) => !s)}>
          <Plus size={13} />
        </button>
      </div>

      {showNewBranch && (
        <div style={{ display: 'flex', gap: 4 }}>
          <input
            className="input-field"
            style={{ flex: 1 }}
            placeholder="feature/my-branch"
            value={newBranchName}
            onChange={(e) => setNewBranchName(e.target.value)}
          />
          <button
            className="btn btn-primary"
            onClick={async () => {
              if (newBranchName.trim()) {
                await git.checkout(newBranchName.trim(), true, repo.rootPath);
                setNewBranchName('');
                setShowNewBranch(false);
              }
            }}
          >
            Create
          </button>
        </div>
      )}
    </>
  );
};
