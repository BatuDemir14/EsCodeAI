import React, { useState } from 'react';
import { ChevronDown, ChevronRight, FileCode2, FileDiff } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import type { PendingDiffChange } from '../../../types/api';
import { diffAddress } from '../../explorer/roots';
import { workspaceRoots } from '../../explorer/store';

/** Turn Summary Card: "1 file changed +480 -0 >   [Review]" (Images 1 & 4) */
export const DiffCard: React.FC<{
  diffs: PendingDiffChange[];
  pendingDiffs: PendingDiffChange[];
  onInspectDiff: (d: PendingDiffChange) => void;
  onOpenFile: (relPath: string) => void;
  onAcceptDiff: (id: string) => Promise<void>;
  onRejectDiff: (id: string) => Promise<void>;
}> = ({ diffs, pendingDiffs, onInspectDiff, onOpenFile, onAcceptDiff, onRejectDiff }) => {
  const [expanded, setExpanded] = useState(false);
  if (!diffs || diffs.length === 0) return null;

  const resolvedDiffs = diffs.map((d) => {
    const live = pendingDiffs.find(
      (p) => p.id === d.id || p.relativePath.toLowerCase() === d.relativePath.toLowerCase()
    );
    return { snapshot: d, live };
  });

  const totalAdded = resolvedDiffs.reduce((acc, x) => acc + (x.live?.addedLines ?? x.snapshot.addedLines), 0);
  const totalRemoved = resolvedDiffs.reduce((acc, x) => acc + (x.live?.removedLines ?? x.snapshot.removedLines), 0);
  const primary = resolvedDiffs[0].live ?? resolvedDiffs[0].snapshot;

  return (
    <div className="turn-changes-card">
      <div className="turn-changes-header">
        <div
          style={{ display: 'flex', alignItems: 'center', gap: 7, cursor: 'pointer', fontSize: 12.5, color: '#a1a1aa' }}
          {...pressable(() => setExpanded((v) => !v))}
        >
          <span>
            {diffs.length} {diffs.length === 1 ? 'file' : 'files'} changed
          </span>
          <span style={{ color: '#4ade80', fontFamily: 'var(--font-mono)', fontWeight: 600 }}>+{totalAdded}</span>
          <span style={{ color: '#f87171', fontFamily: 'var(--font-mono)', fontWeight: 600 }}>-{totalRemoved}</span>
          {expanded ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
        </div>

        <button
          className="review-pill-btn"
          onClick={() => onInspectDiff(primary)}
          title="Değişiklikleri editörde satır satır incele (Accept / Reject)"
          aria-label="Değişiklikleri editörde satır satır incele (Accept / Reject)"
        >
          <FileDiff size={13} /> Review
        </button>
      </div>

      {expanded && (
        <div
          style={{
            borderTop: '1px solid rgba(255,255,255,0.06)',
            padding: '6px 10px',
            display: 'flex',
            flexDirection: 'column',
            gap: 5
          }}
        >
          {resolvedDiffs.map(({ snapshot, live }) => {
            const target = live ?? snapshot;
            const isPending = Boolean(live && live.status === 0);
            return (
              <div
                key={snapshot.id}
                style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', fontSize: 12 }}
              >
                <div
                  style={{ display: 'flex', alignItems: 'center', gap: 6, cursor: 'pointer' }}
                  {...pressable(() =>
                    isPending ? onInspectDiff(target) : onOpenFile(diffAddress(workspaceRoots(), target))
                  )}
                >
                  <FileCode2 size={13} color="#f59e0b" />
                  <span style={{ color: '#e4e4e7', fontWeight: 500 }}>{target.relativePath}</span>
                  <span style={{ color: '#4ade80', fontFamily: 'var(--font-mono)', fontSize: 11 }}>
                    +{target.addedLines}
                  </span>
                  <span style={{ color: '#f87171', fontFamily: 'var(--font-mono)', fontSize: 11 }}>
                    -{target.removedLines}
                  </span>
                </div>

                {isPending && (
                  <div style={{ display: 'flex', gap: 5 }}>
                    <button
                      className="btn btn-success"
                      style={{ padding: '1px 7px', fontSize: 11 }}
                      onClick={() => onAcceptDiff(target.id)}
                    >
                      Accept
                    </button>
                    <button
                      className="btn btn-danger"
                      style={{ padding: '1px 7px', fontSize: 11 }}
                      onClick={() => onRejectDiff(target.id)}
                    >
                      Reject
                    </button>
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
};
