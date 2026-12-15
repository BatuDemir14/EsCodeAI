import React from 'react';
import type { GitRootStatus } from '../../../types/api';
import { useGitStore } from '../store';
import { useDraftState } from '../../../shared/hooks/useDraftState';

export const GitRemoteBox: React.FC<{ repo: GitRootStatus }> = ({ repo }) => {
  const git = useGitStore.getState();
  const gitRemoteUrl = repo.remoteUrl;
  const [showRemoteBox, setShowRemoteBox] = useDraftState(`git.showRemoteBox:${repo.rootId}`, false);
  const [remoteUrlInput, setRemoteUrlInput] = useDraftState(`git.remoteUrlInput:${repo.rootId}`, '');

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
      <div
        style={{
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          fontSize: 11,
          color: 'var(--text-muted)'
        }}
      >
        <span
          style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}
          title={gitRemoteUrl || 'Remote bağlı değil'}
        >
          origin: <code>{gitRemoteUrl || '(bağlı değil)'}</code>
        </span>
        <button
          className="icon-btn"
          style={{ fontSize: 10.5, padding: '1px 5px' }}
          onClick={() => {
            setRemoteUrlInput(gitRemoteUrl || '');
            setShowRemoteBox((v) => !v);
          }}
        >
          {gitRemoteUrl ? 'Değiştir' : '+ Bağla'}
        </button>
      </div>
      {showRemoteBox && (
        <div style={{ display: 'flex', gap: 4 }}>
          <input
            className="input-field"
            style={{ flex: 1, fontSize: 11.5 }}
            aria-label={`Remote URL of ${repo.rootName}`}
            placeholder="https://github.com/user/repo.git"
            value={remoteUrlInput}
            onChange={(e) => setRemoteUrlInput(e.target.value)}
          />
          <button
            className="btn btn-primary"
            style={{ padding: '3px 8px', fontSize: 11.5 }}
            onClick={async () => {
              if (!remoteUrlInput.trim()) return;
              await git.setRemote(remoteUrlInput.trim(), repo.rootPath);
              setShowRemoteBox(false);
            }}
          >
            Kaydet
          </button>
        </div>
      )}
    </div>
  );
};
