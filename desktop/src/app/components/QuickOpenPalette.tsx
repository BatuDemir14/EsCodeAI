import React, { useEffect, useMemo, useState } from 'react';
import { useEditorStore } from '../../features/editor/store';
import { listWorkspaceFiles, useWorkspaceStore } from '../../features/explorer/store';
import { pressable } from '../../shared/helpers/a11y';
import { shortcutLabel } from '../../shared/helpers/platform';

const MAX_MATCHES = 30;

/** Filters workspace files by a case-insensitive substring; an empty query lists the first files. */
export function filterQuickOpen(files: string[], query: string): string[] {
  const q = query.trim().toLowerCase();
  if (!q) return files.slice(0, MAX_MATCHES);
  return files.filter((p) => p.toLowerCase().includes(q)).slice(0, MAX_MATCHES);
}

/** VS Code style Ctrl/Cmd+P quick-open file palette. */
export const QuickOpenPalette: React.FC = () => {
  const [show, setShow] = useState(false);
  const [query, setQuery] = useState('');
  const tree = useWorkspaceStore((s) => s.tree);
  const openFile = useEditorStore((s) => s.openFile);

  useEffect(() => {
    const onGlobalKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && !e.shiftKey && e.key.toLowerCase() === 'p') {
        e.preventDefault();
        setQuery('');
        setShow((v) => !v);
      } else if (e.key === 'Escape' && show) {
        setShow(false);
      }
    };
    window.addEventListener('keydown', onGlobalKeyDown);
    return () => window.removeEventListener('keydown', onGlobalKeyDown);
  }, [show]);

  const allFiles = useMemo(() => listWorkspaceFiles(tree), [tree]);
  const matches = useMemo(() => filterQuickOpen(allFiles, query), [allFiles, query]);

  if (!show) return null;

  const open = (rel: string) => {
    setShow(false);
    void openFile(rel);
  };

  return (
    <div className="quick-open-overlay" role="presentation" onClick={() => setShow(false)}>
      <div className="quick-open-box" role="presentation" onClick={(e) => e.stopPropagation()}>
        <input
          className="quick-open-input"
          autoFocus
          aria-label="Quick open file"
          placeholder={`Dosya adına göre hızlı aç (${shortcutLabel('Ctrl+P')})...`}
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && matches.length > 0) {
              e.preventDefault();
              open(matches[0]);
            } else if (e.key === 'Escape') {
              setShow(false);
            }
          }}
        />
        <div className="quick-open-list">
          {matches.length === 0 ? (
            <div style={{ padding: 12, color: 'var(--text-muted)', textAlign: 'center', fontSize: 12 }}>
              Eşleşen dosya bulunamadı.
            </div>
          ) : (
            matches.map((rel, i) => (
              <div key={rel} className={`quick-open-item ${i === 0 ? 'active' : ''}`} {...pressable(() => open(rel))}>
                <span style={{ fontWeight: 500 }}>{rel.split('/').pop()}</span>
                <span
                  style={{
                    fontSize: 11,
                    color: '#8e8e93',
                    overflow: 'hidden',
                    textOverflow: 'ellipsis',
                    whiteSpace: 'nowrap'
                  }}
                >
                  {rel}
                </span>
              </div>
            ))
          )}
        </div>
      </div>
    </div>
  );
};
