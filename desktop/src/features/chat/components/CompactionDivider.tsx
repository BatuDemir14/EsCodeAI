import React, { useState } from 'react';
import { ChevronDown, ChevronRight } from 'lucide-react';
import type { ChatMessage } from '../../../types/api';

interface CompactionDividerProps {
  /** The stored `summary` message. */
  summary: ChatMessage;
}

/** Marks where older messages were summarised; clicking it shows the summary the model now receives instead. */
export const CompactionDivider: React.FC<CompactionDividerProps> = ({ summary }) => {
  const [open, setOpen] = useState(false);
  const count = summary.compactedMessageCount ?? 0;

  return (
    <div data-testid="compaction-divider" style={{ margin: '10px 0' }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
        <span style={{ flex: 1, height: 1, background: 'var(--border-subtle)' }} />
        <button
          type="button"
          className="chip"
          style={{ cursor: 'pointer', fontSize: 11 }}
          aria-expanded={open}
          title={open ? 'Özeti gizle' : 'Modele gönderilen özeti göster'}
          onClick={() => setOpen((v) => !v)}
        >
          {open ? <ChevronDown size={11} /> : <ChevronRight size={11} />}
          Önceki {count} mesaj özetlendi
        </button>
        <span style={{ flex: 1, height: 1, background: 'var(--border-subtle)' }} />
      </div>
      {open && (
        <div
          data-testid="compaction-summary"
          style={{
            marginTop: 8,
            padding: '8px 10px',
            border: '1px solid var(--border-subtle)',
            borderRadius: 6,
            fontSize: 12,
            color: 'var(--text-secondary)',
            whiteSpace: 'pre-wrap'
          }}
        >
          {summary.content}
          {summary.compactedFiles && summary.compactedFiles.length > 0 && (
            <div data-testid="compaction-files" style={{ marginTop: 8 }}>
              Özetlenen bölümde değişen dosyalar: {summary.compactedFiles.join(', ')}
            </div>
          )}
        </div>
      )}
    </div>
  );
};
