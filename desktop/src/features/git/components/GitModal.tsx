import React, { useId } from 'react';
import { X } from 'lucide-react';

interface GitModalProps {
  title: React.ReactNode;
  icon?: React.ReactNode;
  /** Escape, the backdrop and the close button are ignored while busy. */
  busy?: boolean;
  width?: number;
  onClose: () => void;
  children: React.ReactNode;
  footer: React.ReactNode;
  role?: 'dialog' | 'alertdialog';
}

/** Shell of the Git panel's dialogs: backdrop, title with a close button, body (its description) and footer buttons. */
export const GitModal: React.FC<GitModalProps> = ({
  title,
  icon,
  busy = false,
  width = 480,
  onClose,
  children,
  footer,
  role = 'dialog'
}) => {
  const titleId = useId();
  const descId = useId();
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
        style={{ width, maxWidth: '92vw', background: 'var(--bg-surface)' }}
        role={role}
        aria-modal="true"
        aria-labelledby={titleId}
        aria-describedby={descId}
      >
        <div className="setting-row">
          <strong id={titleId} style={{ fontSize: 14.5, display: 'flex', alignItems: 'center', gap: 6 }}>
            {icon}
            {title}
          </strong>
          <button className="icon-btn" aria-label="Kapat" onClick={onClose} disabled={busy}>
            <X size={16} />
          </button>
        </div>
        <div id={descId} style={{ fontSize: 12.5, lineHeight: 1.55, display: 'flex', flexDirection: 'column', gap: 6 }}>
          {children}
        </div>
        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, marginTop: 12 }}>{footer}</div>
      </div>
    </div>
  );
};

const MAX_FILES = 8;

/** Up to eight paths in monospace, then "ve N dosya daha". */
export const GitFileList: React.FC<{ paths: string[]; label?: string }> = ({ paths, label }) => {
  const shown = paths.slice(0, MAX_FILES);
  const more = paths.length - shown.length;
  if (shown.length === 0) return null;
  return (
    <ul
      aria-label={label}
      style={{ margin: 0, paddingLeft: 18, fontFamily: 'var(--font-mono, monospace)', fontSize: 11.5 }}
    >
      {shown.map((p) => (
        <li key={p} style={{ overflowWrap: 'anywhere' }}>
          {p}
        </li>
      ))}
      {more > 0 && <li style={{ listStyle: 'none', color: 'var(--text-muted)' }}>ve {more} dosya daha</li>}
    </ul>
  );
};
