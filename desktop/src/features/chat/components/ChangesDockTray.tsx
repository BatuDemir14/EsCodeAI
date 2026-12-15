import React, { useState } from 'react';
import { Check, ChevronDown, ChevronUp, FileDiff, X } from 'lucide-react';
import { useEditorStore } from '../../editor/store';
import { useWorkspaceStore } from '../../explorer/store';
import { pressable } from '../../../shared/helpers/a11y';

/** Windows-style absolute path shown next to a changed file (matches the backend's display format). */
export function fullPathDisplay(workspacePath: string, relativePath: string): string {
  return workspacePath ? `${workspacePath.replace(/[/\\]+$/, '')}\\${relativePath.replace(/\//g, '\\')}` : relativePath;
}

/** Docked "N Files With Changes [Reject all] [Accept all]" tray above the composer. */
export const ChangesDockTray: React.FC = () => {
  const pendingDiffs = useEditorStore((s) => s.pendingDiffs);
  const workspacePath = useWorkspaceStore((s) => s.workspacePath);
  // Several roots: each change is shown under the folder of its own project.
  const multiRoot = useWorkspaceStore((s) => s.roots.length > 1);
  const editor = useEditorStore.getState();
  const [dockFilesOpen, setDockFilesOpen] = useState(false);

  if (pendingDiffs.length === 0) return null;

  return (
    <div className="changes-dock-tray">
      {dockFilesOpen &&
        pendingDiffs.map((d) => {
          return (
            <div
              key={d.id}
              className="changes-dock-file-row"
              {...pressable(() => editor.inspectPendingDiff(d))}
              title="Değişiklikleri editörde incelemek için tıkla"
            >
              <span style={{ color: '#f59e0b', fontSize: 13, lineHeight: 1 }}>⊡</span>
              <span style={{ color: '#4ade80', fontFamily: 'var(--font-mono)', fontSize: 11.5 }}>+{d.addedLines}</span>
              <span style={{ color: '#f87171', fontFamily: 'var(--font-mono)', fontSize: 11.5 }}>
                -{d.removedLines}
              </span>
              <strong style={{ color: '#f4f4f5', fontWeight: 600 }}>{d.relativePath.split('/').pop()}</strong>
              <span
                style={{
                  color: '#71717a',
                  fontSize: 11.5,
                  overflow: 'hidden',
                  textOverflow: 'ellipsis',
                  whiteSpace: 'nowrap',
                  flex: 1
                }}
              >
                {fullPathDisplay(multiRoot ? d.workspacePath : workspacePath, d.relativePath)}
              </span>
              <button
                className="icon-btn"
                style={{ color: '#4ade80', padding: 2 }}
                title="Accept file"
                aria-label="Accept file"
                onClick={(e) => {
                  e.stopPropagation();
                  editor.acceptDiff(d.id);
                }}
              >
                <Check size={13} />
              </button>
              <button
                className="icon-btn"
                style={{ color: '#f87171', padding: 2 }}
                title="Reject & Revert file"
                aria-label="Reject & Revert file"
                onClick={(e) => {
                  e.stopPropagation();
                  editor.rejectDiff(d.id);
                }}
              >
                <X size={13} />
              </button>
            </div>
          );
        })}

      <div className="changes-dock-footer">
        <div
          style={{
            display: 'flex',
            alignItems: 'center',
            gap: 6,
            cursor: 'pointer',
            color: '#e4e4e7',
            fontWeight: 500
          }}
          {...pressable(() => setDockFilesOpen((v) => !v))}
        >
          <FileDiff size={13} color="#a1a1aa" />
          <span>
            {pendingDiffs.length} {pendingDiffs.length === 1 ? 'File' : 'Files'} With Changes
          </span>
          {dockFilesOpen ? <ChevronUp size={13} color="#71717a" /> : <ChevronDown size={13} color="#71717a" />}
        </div>

        <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          <button className="reject-all-link" onClick={editor.rejectAllDiffs}>
            Reject all
          </button>
          <button className="accept-all-pill" onClick={editor.acceptAllDiffs}>
            Accept all
          </button>
        </div>
      </div>
    </div>
  );
};
