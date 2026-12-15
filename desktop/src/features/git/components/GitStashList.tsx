import React, { useEffect, useState } from 'react';
import { ChevronDown, ChevronRight, Download, Trash2, Upload } from 'lucide-react';
import { useDraftState } from '../../../shared/hooks/useDraftState';
import type { GitRootStatus } from '../../../types/api';
import type { GitStashEntry } from '../../../types/gitStash';
import { useGitBulkStore } from '../bulkStore';
import { sectionTitleStyle } from './GitChangeSection';
import { GitConfirmDialog } from './GitConfirmDialog';

const NO_STASHES: GitStashEntry[] = [];

/** "Stashes" of one repository: every `git stash list` entry with Apply, Pop and Drop (asks first). */
export const GitStashList: React.FC<{ repo: GitRootStatus }> = ({ repo }) => {
  const root = repo.rootPath;
  const stashes = useGitBulkStore((s) => s.stashes[root] ?? NO_STASHES);
  const [collapsed, setCollapsed] = useDraftState(`git.stashesCollapsed:${repo.rootId || root}`, false);
  const [dropping, setDropping] = useState<GitStashEntry | null>(null);
  const bodyId = `git-stashes-${repo.rootId || 'single'}`;

  // Reload after every workspace refresh (a new `repo` object): stashes change with checkouts, commits and stashes.
  useEffect(() => {
    void useGitBulkStore.getState().loadStashes(root);
  }, [repo, root]);

  const bulk = useGitBulkStore.getState();
  return (
    <div>
      <button
        type="button"
        className="git-section-toggle"
        aria-expanded={!collapsed}
        aria-controls={bodyId}
        onClick={() => setCollapsed((v) => !v)}
        style={{
          ...sectionTitleStyle,
          display: 'flex',
          alignItems: 'center',
          gap: 3,
          background: 'none',
          border: 0,
          padding: 0,
          cursor: 'pointer'
        }}
      >
        {collapsed ? <ChevronRight size={12} /> : <ChevronDown size={12} />}
        STASH'LER ({stashes.length})
      </button>
      {!collapsed && (
        <div id={bodyId} style={{ marginTop: 4 }}>
          {stashes.length === 0 && <div style={{ fontSize: 12, color: 'var(--text-muted)' }}>Stash yok</div>}
          <ul aria-label={`Stash'ler: ${repo.rootName}`} style={{ listStyle: 'none', margin: 0, padding: 0 }}>
            {stashes.map((s) => (
              <li key={s.ref} className="tree-row" style={{ alignItems: 'flex-start' }}>
                <div style={{ flex: 1, minWidth: 0 }}>
                  <div className="tree-name" title={s.message} style={{ overflow: 'hidden', textOverflow: 'ellipsis' }}>
                    {s.message || s.ref}
                  </div>
                  <div style={{ fontSize: 10.5, color: 'var(--text-muted)' }}>
                    {s.ref}
                    {s.branch && ` · ${s.branch}`}
                    {s.relativeDate && ` · ${s.relativeDate}`}
                  </div>
                </div>
                <button
                  className="icon-btn"
                  title="Uygula (stash kalır)"
                  aria-label={`${s.ref} stash'ini uygula`}
                  onClick={() => void bulk.applyStash(s.ref, root)}
                >
                  <Download size={12} />
                </button>
                <button
                  className="icon-btn"
                  title="Uygula ve sil (pop)"
                  aria-label={`${s.ref} stash'ini uygula ve sil`}
                  onClick={() => void bulk.popStash(s.ref, root)}
                >
                  <Upload size={12} />
                </button>
                <button
                  className="icon-btn"
                  title="Sil"
                  aria-label={`${s.ref} stash'ini sil`}
                  onClick={() => setDropping(s)}
                >
                  <Trash2 size={12} />
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}
      {dropping && (
        <GitConfirmDialog
          title={`${dropping.ref} silinsin mi?`}
          danger
          confirmLabel="Stash'i sil"
          message={
            <p style={{ margin: 0 }}>
              “{dropping.message || dropping.ref}” stash'indeki değişiklikler kalıcı olarak silinir. Bu işlem GERİ
              ALINAMAZ.
            </p>
          }
          onConfirm={() => bulk.dropStash(dropping.ref, root)}
          onClose={() => setDropping(null)}
        />
      )}
    </div>
  );
};
