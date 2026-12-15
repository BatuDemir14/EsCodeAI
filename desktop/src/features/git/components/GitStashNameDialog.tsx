import React, { useEffect, useRef, useState } from 'react';
import { Archive } from 'lucide-react';
import { GitFileList, GitModal } from './GitModal';

interface GitStashNameDialogProps {
  /** Files that will be stashed; empty for "Stash All" (every change). */
  paths: string[];
  defaultName: string;
  onConfirm: (name: string) => Promise<unknown>;
  onClose: () => void;
}

/** Asks for the stash message (like VS Code's "Stash message" prompt). An empty name lets git name it. */
export const GitStashNameDialog: React.FC<GitStashNameDialogProps> = ({ paths, defaultName, onConfirm, onClose }) => {
  const [name, setName] = useState(defaultName);
  const [busy, setBusy] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    inputRef.current?.focus();
    inputRef.current?.select();
  }, []);

  const confirm = async () => {
    if (busy) return;
    setBusy(true);
    try {
      await onConfirm(name.trim());
    } finally {
      setBusy(false);
      onClose();
    }
  };

  return (
    <GitModal
      title={paths.length > 0 ? `${paths.length} dosya stash'lensin mi?` : "Tüm değişiklikler stash'lensin mi?"}
      icon={<Archive size={16} color="var(--accent)" />}
      busy={busy}
      onClose={onClose}
      footer={
        <>
          <button className="btn" onClick={onClose} disabled={busy}>
            Vazgeç
          </button>
          <button className="btn btn-primary" disabled={busy} onClick={() => void confirm()}>
            {busy ? 'Stash’leniyor…' : 'Stash’le'}
          </button>
        </>
      }
    >
      <p style={{ margin: 0 }}>
        {paths.length > 0
          ? 'Seçili dosyaların değişiklikleri (izlenmeyenler dahil) saklanır ve çalışma alanından kaldırılır.'
          : 'Tüm değişiklikler (stage’lenmiş ve izlenmeyen dosyalar dahil) saklanır ve çalışma alanı temizlenir.'}{' '}
        Daha sonra “Stash’ler” bölümünden geri alabilirsiniz.
      </p>
      <GitFileList paths={paths} label="Stash'lenecek dosyalar" />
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
    </GitModal>
  );
};
