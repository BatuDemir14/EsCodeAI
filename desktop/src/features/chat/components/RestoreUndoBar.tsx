import React from 'react';
import { Undo2, X } from 'lucide-react';
import { useCheckpointStore } from '../checkpointStore';

/** Shown after a restore that changed files: one click puts the files back as they were before it. */
export const RestoreUndoBar: React.FC<{ sessionId: string }> = ({ sessionId }) => {
  const undo = useCheckpointStore((s) => s.undo);
  if (!undo || undo.sessionId !== sessionId) return null;

  return (
    <div className="work-trace-drawer" role="status" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
      <span style={{ flex: 1 }}>Dosyalar önceki bir noktaya geri yüklendi.</span>
      <button
        className="btn"
        style={{ display: 'inline-flex', alignItems: 'center', gap: 5 }}
        onClick={() => void useCheckpointStore.getState().undoLastRestore()}
      >
        <Undo2 size={12} /> Geri yüklemeyi geri al
      </button>
      <button
        className="turn-footer-icon"
        aria-label="Bildirimi kapat"
        title="Bildirimi kapat"
        onClick={() => useCheckpointStore.getState().dismissUndo()}
      >
        <X size={13} />
      </button>
    </div>
  );
};
