import React, { useState } from 'react';
import type { GitRootStatus } from '../../../types/api';
import { useGitStore } from '../store';
import { GitCommit, Sparkles } from 'lucide-react';
import { GitRemoteBox } from './GitRemoteBox';
import { GitSyncActions } from './GitSyncActions';
import { useDraftState } from '../../../shared/hooks/useDraftState';

export const GitCommitBox: React.FC<{ repo: GitRootStatus }> = ({ repo }) => {
  const git = useGitStore.getState();
  const [commitMessage, setCommitMessage] = useDraftState(`git.commitMessage:${repo.rootId}`, '');
  const [generatingCommit, setGeneratingCommit] = useState(false);

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
      <textarea
        className="input-field"
        rows={3}
        aria-label={`Commit message for ${repo.rootName}`}
        placeholder="Commit message (or generate with AI)..."
        value={commitMessage}
        onChange={(e) => setCommitMessage(e.target.value)}
      />
      <div style={{ display: 'flex', gap: 5 }}>
        <button
          className="btn"
          style={{ flex: 1 }}
          disabled={generatingCommit}
          onClick={async () => {
            setGeneratingCommit(true);
            try {
              const msg = await git.generateCommitMessage(repo.rootPath);
              setCommitMessage(msg);
            } finally {
              setGeneratingCommit(false);
            }
          }}
        >
          <Sparkles size={13} color="var(--purple)" />
          {generatingCommit ? 'Generating...' : 'AI Message'}
        </button>
        <button
          className="btn btn-primary"
          style={{ flex: 1 }}
          disabled={!commitMessage.trim()}
          onClick={async () => {
            await git.commit(commitMessage.trim(), repo.rootPath);
            setCommitMessage('');
          }}
        >
          <GitCommit size={13} /> Commit
        </button>
      </div>
      <GitSyncActions repo={repo} />
      <GitRemoteBox repo={repo} />
    </div>
  );
};
