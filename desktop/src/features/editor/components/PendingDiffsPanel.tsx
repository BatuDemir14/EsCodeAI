import React from 'react';
import { FileDiff } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import type { PendingDiffChange, WorkspaceRoot } from '../../../types/api';
import { diffRoot, isMultiRoot } from '../../explorer/roots';
import { useWorkspaceRoots } from '../../explorer/store';
import { useEditorStore } from '../store';

/** Diffs in list order, split by workspace root (one unnamed group for a single folder). */
export function groupDiffsByRoot(
  diffs: PendingDiffChange[],
  roots: readonly WorkspaceRoot[]
): { rootName: string; diffs: PendingDiffChange[] }[] {
  if (!isMultiRoot(roots)) return diffs.length > 0 ? [{ rootName: '', diffs }] : [];
  const groups: { rootName: string; diffs: PendingDiffChange[] }[] = [];
  for (const diff of diffs) {
    const rootName = diffRoot(roots, diff)?.name ?? diff.rootName ?? diff.workspacePath;
    const group = groups.find((g) => g.rootName === rootName);
    if (group) group.diffs.push(diff);
    else groups.push({ rootName, diffs: [diff] });
  }
  return groups;
}

/** Bottom-dock list of AI changes waiting for review. */
export const PendingDiffsPanel: React.FC = () => {
  const pendingDiffs = useEditorStore((s) => s.pendingDiffs);
  const editor = useEditorStore.getState();
  const roots = useWorkspaceRoots();

  return (
    <div style={{ flex: 1, overflowY: 'auto', padding: 10, display: 'flex', flexDirection: 'column', gap: 6 }}>
      {pendingDiffs.length === 0 ? (
        <div style={{ color: 'var(--text-muted)' }}>No pending AI code changes waiting for review.</div>
      ) : (
        groupDiffsByRoot(pendingDiffs, roots).map((group) => (
          <section
            key={group.rootName}
            aria-label={group.rootName ? `Pending changes in ${group.rootName}` : 'Pending changes'}
            style={{ display: 'flex', flexDirection: 'column', gap: 6 }}
          >
            {group.rootName && (
              <div className="group-heading">
                {group.rootName} <span className="group-heading-count">({group.diffs.length})</span>
              </div>
            )}
            {group.diffs.map((d) => (
              <div key={d.id} className="setting-row tool-pill" style={{ margin: 0 }}>
                <div
                  style={{ cursor: 'pointer', display: 'flex', alignItems: 'center', gap: 8 }}
                  {...pressable(() => editor.inspectPendingDiff(d))}
                >
                  <FileDiff size={14} color="var(--accent)" />
                  <strong>{d.relativePath}</strong>
                  <span style={{ color: 'var(--success)' }}>+{d.addedLines}</span>
                  <span style={{ color: 'var(--danger)' }}>-{d.removedLines}</span>
                  {d.isNewFile && <span className="chip">NEW</span>}
                </div>
                <div style={{ display: 'flex', gap: 6 }}>
                  <button className="btn" style={{ padding: '2px 8px' }} onClick={() => editor.inspectPendingDiff(d)}>
                    View Diff
                  </button>
                  <button
                    className="btn btn-success"
                    style={{ padding: '2px 8px' }}
                    onClick={() => editor.acceptDiff(d.id)}
                  >
                    Accept
                  </button>
                  <button
                    className="btn btn-danger"
                    style={{ padding: '2px 8px' }}
                    onClick={() => editor.rejectDiff(d.id)}
                  >
                    Reject
                  </button>
                </div>
              </div>
            ))}
          </section>
        ))
      )}
    </div>
  );
};
