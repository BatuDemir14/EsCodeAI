import React from 'react';
import { AlertTriangle } from 'lucide-react';
import { useGitErrorStore } from '../errorStore';
import { GitModal } from './GitModal';

/** Shows a long git error in full (toasts truncate), selectable so it can be copied. */
export const GitErrorDialog: React.FC = () => {
  const error = useGitErrorStore((s) => s.error);
  const close = useGitErrorStore((s) => s.close);
  if (!error) return null;
  return (
    <GitModal
      title={error.title}
      icon={<AlertTriangle size={16} color="var(--danger, #ef4444)" />}
      width={560}
      role="alertdialog"
      onClose={close}
      footer={
        <>
          <button className="btn" onClick={() => void navigator.clipboard?.writeText(error.detail)}>
            Kopyala
          </button>
          <button className="btn btn-primary" onClick={close} autoFocus>
            Tamam
          </button>
        </>
      }
    >
      <pre
        style={{
          margin: 0,
          maxHeight: 320,
          overflow: 'auto',
          whiteSpace: 'pre-wrap',
          overflowWrap: 'anywhere',
          fontFamily: 'var(--font-mono, monospace)',
          fontSize: 11.5,
          userSelect: 'text'
        }}
      >
        {error.detail}
      </pre>
    </GitModal>
  );
};
