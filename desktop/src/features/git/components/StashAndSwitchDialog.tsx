import React, { useEffect, useId, useRef, useState } from 'react';
import { Archive, X } from 'lucide-react';
import { type BlockedBranchSwitch, defaultStashName } from '../branchSwitch';

interface StashAndSwitchDialogProps {
  blocked: BlockedBranchSwitch;
  onConfirm: (stashName: string) => Promise<void>;
  onClose: () => void;
}

const MAX_FILES = 8;

/**
 * Git refused a branch switch because local changes would be overwritten. Offers to stash them under a name the user
 * picks and then switch. "Vazgeç" changes nothing.
 */
export const StashAndSwitchDialog: React.FC<StashAndSwitchDialogProps> = ({ blocked, onConfirm, onClose }) => {
  const [name, setName] = useState(() => defaultStashName(blocked.from, blocked.to));
  const [busy, setBusy] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const titleId = useId();
  const descId = useId();

  useEffect(() => {
    inputRef.current?.focus();
    inputRef.current?.select();
  }, []);

  const confirm = async () => {
    if (busy || !name.trim()) return;
    setBusy(true);
    try {
      await onConfirm(name.trim());
    } finally {
      setBusy(false);
    }
  };

  const shown = blocked.files.slice(0, MAX_FILES);
  const more = blocked.files.length - shown.length;

  return (
    <div
      className="modal-backdrop"
      role="presentation"
      onKeyDown={(e) => {
        if (e.key === 'Escape' && !busy) {
          e.stopPropagation();
          onClose();
        }
      }}
      onClick={(e) => {
        if (e.target === e.currentTarget && !busy) onClose();
      }}
    >
      <div
        className="setting-card"
        style={{ width: 500, background: 'var(--bg-surface)' }}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        aria-describedby={descId}
      >
        <div className="setting-row">
          <strong id={titleId} style={{ fontSize: 15, display: 'flex', alignItems: 'center', gap: 6 }}>
            <Archive size={16} color="var(--accent)" /> Değişiklikler stash'lenip “{blocked.to}” dalına geçilsin mi?
          </strong>
          <button className="icon-btn" aria-label="Kapat" onClick={onClose} disabled={busy}>
            <X size={16} />
          </button>
        </div>
        <div id={descId} style={{ fontSize: 12.5, lineHeight: 1.55, display: 'flex', flexDirection: 'column', gap: 6 }}>
          <p style={{ margin: 0 }}>
            “{blocked.from}” dalındaki kaydedilmemiş değişiklikler “{blocked.to}” dalına geçişi engelliyor. Kabul
            ederseniz değişiklikler (izlenmeyen dosyalar dahil) aşağıdaki adla stash'lenir ve dal değiştirilir.
            Değişiklikleri daha sonra “Pop” ile geri alabilirsiniz.
          </p>
          {shown.length > 0 && (
            <ul style={{ margin: 0, paddingLeft: 18, fontFamily: 'var(--font-mono, monospace)', fontSize: 11.5 }}>
              {shown.map((f) => (
                <li key={f} style={{ overflowWrap: 'anywhere' }}>
                  {f}
                </li>
              ))}
              {more > 0 && <li style={{ listStyle: 'none', color: 'var(--text-muted)' }}>ve {more} dosya daha</li>}
            </ul>
          )}
          <label style={{ display: 'flex', flexDirection: 'column', gap: 4, marginTop: 4 }}>
            <span style={{ fontWeight: 600 }}>Stash adı</span>
            <input
              ref={inputRef}
              className="input-field"
              value={name}
              disabled={busy}
              onChange={(e) => setName(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') void confirm();
              }}
            />
          </label>
        </div>
        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, marginTop: 12 }}>
          <button className="btn" onClick={onClose} disabled={busy}>
            Vazgeç
          </button>
          <button className="btn btn-primary" disabled={busy || !name.trim()} onClick={() => void confirm()}>
            {busy ? 'Stash’leniyor…' : 'Stash’le ve geç'}
          </button>
        </div>
      </div>
    </div>
  );
};
