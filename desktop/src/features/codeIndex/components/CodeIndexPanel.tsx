import React, { useEffect } from 'react';
import { DatabaseZap, RefreshCw, Trash2, Waypoints } from 'lucide-react';
import { useCodeGraphStore } from '../../codeGraph/store';
import { useWorkspaceRoots } from '../../explorer/store';
import { describeIndex } from '../statusText';
import { stopCodeIndexPolling, useCodeIndexStore } from '../store';

/**
 * Code index of the open project(s), at the bottom of the explorer: what is indexed, how far a running
 * build is, and the actions "İndeksle", "Yeniden indeksle" and "İndeksi sil". One row per workspace root.
 */
export const CodeIndexPanel: React.FC = () => {
  const roots = useWorkspaceRoots();
  const byRoot = useCodeIndexStore((s) => s.byRoot);
  const load = useCodeIndexStore((s) => s.load);
  const build = useCodeIndexStore((s) => s.build);
  const remove = useCodeIndexStore((s) => s.remove);
  const rootKey = roots.map((r) => r.path).join('\n');

  useEffect(() => {
    if (rootKey) void load(rootKey.split('\n'));
    return stopCodeIndexPolling;
  }, [rootKey, load]);

  if (roots.length === 0) return null;

  return (
    <div className="code-index-panel" role="group" aria-label="Kod indeksi">
      <div className="code-index-title">
        <DatabaseZap size={12} aria-hidden="true" /> Kod indeksi
        <button
          type="button"
          className="icon-btn code-index-graph"
          title="Kod Grafiği: bir kavrama bağlı dosyaları katman katman gör"
          aria-label="Kod Grafiğini aç"
          aria-haspopup="dialog"
          onClick={() => useCodeGraphStore.getState().openView()}
        >
          <Waypoints size={13} />
        </button>
      </div>
      {roots.map((root) => {
        const status = byRoot[root.path];
        const busy = status?.state === 'queued' || status?.state === 'indexing';
        const label = roots.length > 1 ? `${root.name}: ` : '';
        return (
          <div className="code-index-row" key={root.path}>
            <div className="code-index-status" role="status" title={status?.warning ?? undefined}>
              {label}
              {describeIndex(status)}
            </div>
            <div className="code-index-actions">
              {!status?.exists ? (
                <button
                  type="button"
                  className="btn btn-primary code-index-btn"
                  disabled={busy || !status}
                  aria-label={`${label}İndeksle`}
                  onClick={() => void build(root.path, false)}
                >
                  İndeksle
                </button>
              ) : (
                <>
                  <button
                    type="button"
                    className="icon-btn"
                    title="Yeniden indeksle"
                    aria-label={`${label}Yeniden indeksle`}
                    disabled={busy}
                    onClick={() => void build(root.path, true)}
                  >
                    <RefreshCw size={13} />
                  </button>
                  <button
                    type="button"
                    className="icon-btn"
                    title="İndeksi sil"
                    aria-label={`${label}İndeksi sil`}
                    onClick={() => {
                      if (window.confirm('Kod indeksi silinsin mi? Proje dosyalarına dokunulmaz.')) {
                        void remove(root.path);
                      }
                    }}
                  >
                    <Trash2 size={13} />
                  </button>
                </>
              )}
            </div>
          </div>
        );
      })}
    </div>
  );
};
