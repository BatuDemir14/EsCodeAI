import React from 'react';
import { Download, RefreshCw, Upload } from 'lucide-react';
import type { GitRootStatus } from '../../../types/api';
import { useGitStore } from '../store';

export const GitSyncActions: React.FC<{ repo: GitRootStatus }> = ({ repo }) => {
  const git = useGitStore.getState();
  const root = repo.rootPath;
  return (
    <>
      <div style={{ display: 'flex', gap: 5 }}>
        <button
          className="btn"
          style={{ flex: 1, fontSize: 11.5 }}
          onClick={() => void git.fetch(root)}
          title="Uzak depoyu güncelle (git fetch)"
          aria-label="Uzak depoyu güncelle (git fetch)"
        >
          <RefreshCw size={11} /> Fetch
        </button>
        <button className="btn" style={{ flex: 1, fontSize: 11.5 }} onClick={() => void git.pull(root)}>
          <Download size={11} /> Pull{repo.behind > 0 ? ` ↓${repo.behind}` : ''}
        </button>
        <button className="btn" style={{ flex: 1, fontSize: 11.5 }} onClick={() => void git.push(root)}>
          <Upload size={11} /> Push{repo.ahead > 0 ? ` ↑${repo.ahead}` : ''}
        </button>
      </div>

      <div style={{ display: 'flex', gap: 5 }}>
        <button
          className="btn"
          style={{ flex: 1, fontSize: 11 }}
          onClick={() => void git.stageAll(root)}
          title="Stage All Changes"
          aria-label="Stage All Changes"
        >
          + Stage All
        </button>
        <button
          className="btn"
          style={{ flex: 1, fontSize: 11 }}
          onClick={() => void git.stash(root)}
          title="Değişiklikleri geçici sakla (git stash)"
          aria-label="Değişiklikleri geçici sakla (git stash)"
        >
          Stash
        </button>
        <button
          className="btn"
          style={{ flex: 1, fontSize: 11 }}
          onClick={() => void git.stashPop(root)}
          title="Saklanan değişiklikleri geri al (git stash pop)"
          aria-label="Saklanan değişiklikleri geri al (git stash pop)"
        >
          Pop
        </button>
      </div>
    </>
  );
};
