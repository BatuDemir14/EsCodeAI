import React from 'react';
import { FileDiff } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import { useEditorStore } from '../store';

/** Bottom-dock list of AI changes waiting for review. */
export const PendingDiffsPanel: React.FC = () => {
  const pendingDiffs = useEditorStore((s) => s.pendingDiffs);
  const editor = useEditorStore.getState();

  return (
    <div style={{ flex: 1, overflowY: 'auto', padding: 10, display: 'flex', flexDirection: 'column', gap: 6 }}>
      {pendingDiffs.length === 0 ? (
        <div style={{ color: 'var(--text-muted)' }}>No pending AI code changes waiting for review.</div>
      ) : (
        pendingDiffs.map((d) => (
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
              <button className="btn btn-danger" style={{ padding: '2px 8px' }} onClick={() => editor.rejectDiff(d.id)}>
                Reject
              </button>
            </div>
          </div>
        ))
      )}
    </div>
  );
};
