import React from 'react';
import { Plus, RotateCcw } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import type { GitRootStatus } from '../../../types/api';
import { useGitStore } from '../store';

const sectionTitleStyle: React.CSSProperties = {
  fontSize: 11,
  fontWeight: 700,
  color: 'var(--text-muted)',
  marginBottom: 4
};

export const GitChangeLists: React.FC<{ repo: GitRootStatus }> = ({ repo }) => {
  const git = useGitStore.getState();
  const root = repo.rootPath;
  const staged = repo.changes.filter((c) => c.isStaged);
  const unstaged = repo.changes.filter((c) => !c.isStaged);

  return (
    <>
      {staged.length > 0 && (
        <div>
          <div style={sectionTitleStyle}>STAGED CHANGES ({staged.length})</div>
          {staged.map((f) => (
            <div
              key={`st-${f.relativePath}`}
              className="tree-row"
              {...pressable(() => void git.viewDiff(f.relativePath, true, root))}
            >
              <span className={`git-badge ${f.displayStatus}`}>{f.displayStatus}</span>
              <span className="tree-name">{f.relativePath}</span>
              <button
                className="icon-btn"
                title="Unstage"
                aria-label="Unstage"
                onClick={(e) => {
                  e.stopPropagation();
                  git.unstage(f.relativePath, root);
                }}
              >
                -
              </button>
            </div>
          ))}
        </div>
      )}

      <div>
        <div style={sectionTitleStyle}>CHANGES ({unstaged.length})</div>
        {unstaged.length === 0 && <div style={{ fontSize: 12, color: 'var(--text-muted)' }}>Working tree clean</div>}
        {unstaged.map((f) => (
          <div
            key={`un-${f.relativePath}`}
            className="tree-row"
            {...pressable(() => void git.viewDiff(f.relativePath, false, root))}
          >
            <span className={`git-badge ${f.displayStatus}`}>{f.displayStatus}</span>
            <span className="tree-name">{f.relativePath}</span>
            <button
              className="icon-btn"
              title="Stage"
              aria-label="Stage"
              onClick={(e) => {
                e.stopPropagation();
                git.stage(f.relativePath, root);
              }}
            >
              <Plus size={12} />
            </button>
            <button
              className="icon-btn"
              title="Discard changes"
              aria-label="Discard changes"
              onClick={(e) => {
                e.stopPropagation();
                if (window.confirm(`Discard uncommitted changes in '${f.relativePath}'?`)) {
                  git.discard(f.relativePath, root);
                }
              }}
            >
              <RotateCcw size={11} />
            </button>
          </div>
        ))}
      </div>

      {repo.recentCommits.length > 0 && (
        <div>
          <div style={sectionTitleStyle}>RECENT COMMITS</div>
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
      )}
    </>
  );
};
