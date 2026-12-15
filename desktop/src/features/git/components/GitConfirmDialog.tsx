import React, { useState } from 'react';
import { AlertTriangle } from 'lucide-react';
import { GitModal } from './GitModal';

interface GitConfirmDialogProps {
  title: string;
  message: React.ReactNode;
  confirmLabel: string;
  danger?: boolean;
  onConfirm: () => Promise<unknown> | void;
  onClose: () => void;
}

/** A yes/no question (e.g. dropping a stash). Focus starts on "Vazgeç" so Enter never destroys anything by accident. */
export const GitConfirmDialog: React.FC<GitConfirmDialogProps> = ({
  title,
  message,
  confirmLabel,
  danger = false,
  onConfirm,
  onClose
}) => {
  const [busy, setBusy] = useState(false);
  const confirm = async () => {
    setBusy(true);
    try {
      await onConfirm();
    } finally {
      setBusy(false);
      onClose();
    }
  };
  return (
    <GitModal
      title={title}
      icon={danger ? <AlertTriangle size={16} color="var(--danger, #ef4444)" /> : undefined}
      busy={busy}
      onClose={onClose}
      role="alertdialog"
      footer={
        <>
          <button className="btn" onClick={onClose} disabled={busy} autoFocus>
            Vazgeç
          </button>
          <button
            className={danger ? 'btn btn-danger' : 'btn btn-primary'}
            onClick={() => void confirm()}
            disabled={busy}
          >
            {confirmLabel}
          </button>
        </>
      }
    >
      {message}
    </GitModal>
  );
};
