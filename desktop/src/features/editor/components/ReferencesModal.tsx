import React from 'react';
import { X } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import { useEditorStore } from '../store';
import type { SymbolReferences } from '../types';

/** Shift+F12 "find all references" peek list. */
export const ReferencesModal: React.FC<{ refs: SymbolReferences; onClose: () => void }> = ({ refs, onClose }) => {
  const symbolRefsModal = refs;
  const editor = useEditorStore.getState();

  return (
    <div className="quick-open-overlay" role="presentation" onClick={onClose}>
      <div className="quick-open-box" role="presentation" onClick={(e) => e.stopPropagation()}>
        <div
          style={{
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            padding: '10px 14px',
            borderBottom: '1px solid rgba(255,255,255,0.1)'
          }}
        >
          <span style={{ fontSize: 13, fontWeight: 600, color: '#f5f5f7' }}>
            Referanslar: <code>{symbolRefsModal.symbol}</code> ({symbolRefsModal.hits.length})
          </span>
          <button className="icon-btn" aria-label="Kapat" onClick={onClose}>
            <X size={14} />
          </button>
        </div>
        <div className="quick-open-list">
          {symbolRefsModal.hits.length === 0 ? (
            <div style={{ padding: 14, color: 'var(--text-muted)', textAlign: 'center', fontSize: 12 }}>
              Referans bulunamadı.
            </div>
          ) : (
            symbolRefsModal.hits.map((h, i) => (
              <div
                key={`${h.relativePath}-${h.lineNumber}-${i}`}
                className="quick-open-item"
                {...pressable(() => {
                  onClose();
                  void editor.openFile(h.relativePath, h.lineNumber);
                })}
              >
                <div style={{ overflow: 'hidden', flex: 1 }}>
                  <div style={{ fontWeight: 600, color: '#64d2ff', fontSize: 12 }}>
                    {h.relativePath}:{h.lineNumber}
                  </div>
                  <div
                    style={{
                      fontFamily: 'var(--font-mono)',
                      fontSize: 11,
                      color: '#aeaeb2',
                      overflow: 'hidden',
                      textOverflow: 'ellipsis',
                      whiteSpace: 'nowrap'
                    }}
                  >
                    {h.linePreview}
                  </div>
                </div>
              </div>
            ))
          )}
        </div>
      </div>
    </div>
  );
};
