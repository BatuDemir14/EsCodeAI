import React from 'react';
import { Download, RefreshCw, Upload } from 'lucide-react';
import type { GitStatusSummary } from '../../../types/api';
import { useGitStore } from '../store';

export const GitSyncActions: React.FC<{ gs: GitStatusSummary }> = ({ gs }) => {
  const git = useGitStore.getState();
  return (
    <>
      <div style={{ display: 'flex', gap: 5 }}>
        <button
          className="btn"
          style={{ flex: 1, fontSize: 11.5 }}
          onClick={git.fetch}
          title="Uzak depoyu güncelle (git fetch)"
          aria-label="Uzak depoyu güncelle (git fetch)"
        >
          <RefreshCw size={11} /> Fetch
        </button>
        <button className="btn" style={{ flex: 1, fontSize: 11.5 }} onClick={git.pull}>
          <Download size={11} /> Pull{gs.behind > 0 ? ` ↓${gs.behind}` : ''}
        </button>
        <button className="btn" style={{ flex: 1, fontSize: 11.5 }} onClick={git.push}>
          <Upload size={11} /> Push{gs.ahead > 0 ? ` ↑${gs.ahead}` : ''}
        </button>
      </div>

      <div style={{ display: 'flex', gap: 5 }}>
        <button
          className="btn"
          style={{ flex: 1, fontSize: 11 }}
          onClick={git.stageAll}
          title="Stage All Changes"
          aria-label="Stage All Changes"
        >
          + Stage All
        </button>
        <button
          className="btn"
          style={{ flex: 1, fontSize: 11 }}
          onClick={git.stash}
          title="Değişiklikleri geçici sakla (git stash)"
          aria-label="Değişiklikleri geçici sakla (git stash)"
        >
          Stash
        </button>
        <button
          className="btn"
          style={{ flex: 1, fontSize: 11 }}
          onClick={git.stashPop}
          title="Saklanan değişiklikleri geri al (git stash pop)"
          aria-label="Saklanan değişiklikleri geri al (git stash pop)"
        >
          Pop
        </button>
      </div>
    </>
  );
};
