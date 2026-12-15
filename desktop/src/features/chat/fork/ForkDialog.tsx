import React, { useEffect, useId, useRef, useState } from 'react';
import { GitBranch, X } from 'lucide-react';

interface ForkDialogProps {
  onConfirm: () => Promise<void>;
  onClose: () => void;
}

/**
 * Confirms a fork (issue #60) and says plainly what it does and does not do: the chat branches, the files stay as
 * they are now, and the restore points remain with the original chat.
 */
export const ForkDialog: React.FC<ForkDialogProps> = ({ onConfirm, onClose }) => {
  const [busy, setBusy] = useState(false);
  const cancelRef = useRef<HTMLButtonElement>(null);
  const boxRef = useRef<HTMLDivElement>(null);
  const titleId = useId();
  const descId = useId();

  useEffect(() => {
    cancelRef.current?.focus();
  }, []);

  const onKeyDown = (e: React.KeyboardEvent<HTMLDivElement>) => {
    if (e.key === 'Escape') {
      e.stopPropagation();
      if (!busy) onClose();
      return;
    }
    if (e.key !== 'Tab' || !boxRef.current) return;
    const focusable = Array.from(boxRef.current.querySelectorAll<HTMLElement>('button:not(:disabled)'));
    if (focusable.length === 0) return;
    const first = focusable[0];
    const last = focusable[focusable.length - 1];
    if (e.shiftKey && document.activeElement === first) {
      e.preventDefault();
      last.focus();
    } else if (!e.shiftKey && document.activeElement === last) {
      e.preventDefault();
      first.focus();
    }
  };

  return (
    <div
      className="modal-backdrop"
      role="presentation"
      onKeyDown={onKeyDown}
      onClick={(e) => {
        if (e.target === e.currentTarget && !busy) onClose();
      }}
    >
      <div
        ref={boxRef}
        className="setting-card"
        style={{ width: 480, background: 'var(--bg-surface)' }}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        aria-describedby={descId}
      >
        <div className="setting-row">
          <strong id={titleId} style={{ fontSize: 15, display: 'flex', alignItems: 'center', gap: 6 }}>
            <GitBranch size={16} color="var(--accent)" /> Bu mesajdan yeni dal oluştur
          </strong>
          <button className="icon-btn" aria-label="Kapat" onClick={onClose} disabled={busy}>
            <X size={16} />
          </button>
        </div>
        <div id={descId} style={{ fontSize: 12.5, lineHeight: 1.55, display: 'flex', flexDirection: 'column', gap: 6 }}>
          <p style={{ margin: 0 }}>
            Bu mesajdan önceki konuşma yeni bir sohbete kopyalanır ve yeni bir sekmede açılır. Bu mesaj, düzenleyip
            yeniden göndermeniz için yazma alanına konur. Asıl sohbet değişmez.
          </p>
          <p style={{ margin: 0, fontWeight: 600 }}>
            Dosyalar geri alınmaz: çalışma alanı şu anki haliyle kalır. Dosyaları da bu noktaya döndürmek için asıl
            sohbetteki “Buraya geri dön” seçeneğini kullanın.
          </p>
          <p style={{ margin: 0, color: 'var(--text-muted)' }}>
            Geri yükleme noktaları asıl sohbette kalır; yeni dal kendi noktalarını ilk turuyla birlikte oluşturur.
          </p>
        </div>
        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, marginTop: 12 }}>
          <button ref={cancelRef} className="btn" onClick={onClose} disabled={busy}>
            Vazgeç
          </button>
          <button
            className="btn btn-primary"
            disabled={busy}
            onClick={async () => {
              setBusy(true);
              try {
                await onConfirm();
              } finally {
                setBusy(false);
                onClose();
              }
            }}
          >
            {busy ? 'Dallanıyor…' : 'Dallan'}
          </button>
        </div>
      </div>
    </div>
  );
};
