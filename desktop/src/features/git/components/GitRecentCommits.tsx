import React from 'react';
import type { GitRootStatus } from '../../../types/api';
import { sectionTitleStyle } from './GitChangeSection';

export const GitRecentCommits: React.FC<{ repo: GitRootStatus }> = ({ repo }) =>
  repo.recentCommits.length > 0 ? (
    <div>
      <div style={{ ...sectionTitleStyle, marginBottom: 4 }}>RECENT COMMITS</div>
      {repo.recentCommits.slice(0, 6).map((c) => (
        <div key={c.hash} className="tool-pill" style={{ padding: '4px 7px' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 10.5, color: 'var(--accent)' }}>
            <span>{c.hash}</span>
            <span>{c.relativeDate}</span>
          </div>
          <div style={{ fontSize: 11.5, color: 'var(--text-primary)' }}>{c.message}</div>
        </div>
      ))}
    </div>
  ) : null;
