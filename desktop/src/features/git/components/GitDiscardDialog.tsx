import React, { useState } from 'react';
import { AlertTriangle } from 'lucide-react';
import type { GitChangedFile } from '../../../types/api';
import { GitFileList, GitModal } from './GitModal';

/** An untracked file: discarding it means deleting it. */
export const isUntracked = (f: GitChangedFile): boolean => f.workTreeStatus === '?' || f.indexStatus === '?';

interface GitDiscardDialogProps {
  files: GitChangedFile[];
  /** "Discard All" from the section header (VS Code asks about ALL changes). */
  all: boolean;
  /** `paths` never includes an untracked file unless `deleteUntracked` (the user ticked the box). */
  onConfirm: (paths: string[], deleteUntracked: boolean) => Promise<unknown>;
  onClose: () => void;
}

/**
 * VS Code's discard confirmation. Tracked files go back to their staged/committed version; untracked files would be
 * deleted forever, so they are only included after the user explicitly ticks the IRREVERSIBLE box.
 */
export const GitDiscardDialog: React.FC<GitDiscardDialogProps> = ({ files, all, onConfirm, onClose }) => {
  const [deleteUntracked, setDeleteUntracked] = useState(false);
  const [busy, setBusy] = useState(false);
  const untracked = files.filter(isUntracked).map((f) => f.relativePath);
  const tracked = files.filter((f) => !isUntracked(f)).map((f) => f.relativePath);
  const count = tracked.length + (deleteUntracked ? untracked.length : 0);

  const title = all
    ? `TÜM değişiklikler (${files.length} dosya) geri alınsın mı?`
    : files.length === 1
      ? `'${files[0].relativePath}' dosyasındaki değişiklikler geri alınsın mı?`
      : `${files.length} dosyadaki değişiklikler geri alınsın mı?`;

  const confirm = async () => {
    if (count === 0) return;
    setBusy(true);
    try {
      await onConfirm(deleteUntracked ? [...tracked, ...untracked] : tracked, deleteUntracked);
    } finally {
      setBusy(false);
      onClose();
    }
  };

  return (
    <GitModal
      title={title}
      icon={<AlertTriangle size={16} color="var(--danger, #ef4444)" />}
      busy={busy}
      role="alertdialog"
      onClose={onClose}
      footer={
        <>
          <button className="btn" onClick={onClose} disabled={busy} autoFocus>
            Vazgeç
          </button>
          <button className="btn btn-danger" disabled={busy || count === 0} onClick={() => void confirm()}>
            {deleteUntracked && untracked.length > 0 ? `${count} dosyayı geri al / sil` : `${count} dosyayı geri al`}
          </button>
        </>
      }
    >
      <p style={{ margin: 0 }}>
        <strong>Bu işlem GERİ ALINAMAZ.</strong>{' '}
        {tracked.length > 0 &&
          `${tracked.length} izlenen dosyadaki kaydedilmemiş değişiklikler kaybolur; dosyalar stage'lenmiş (yoksa son commit'teki) hallerine döner.`}
      </p>
      <GitFileList paths={tracked} label="Geri alınacak dosyalar" />
      {untracked.length > 0 && (
        <>
          <p style={{ margin: 0 }}>
            {untracked.length} dosya Git tarafından izlenmiyor. Geri almak bu dosyaları diskten <strong>SİLER</strong>{' '}
            ve dosyalar SONSUZA DEK kaybolur.
          </p>
          <GitFileList paths={untracked} label="İzlenmeyen dosyalar" />
          <label style={{ display: 'flex', alignItems: 'center', gap: 6, fontWeight: 600 }}>
            <input
              type="checkbox"
              checked={deleteUntracked}
              disabled={busy}
              onChange={(e) => setDeleteUntracked(e.target.checked)}
            />
            İzlenmeyen {untracked.length} dosyayı da kalıcı olarak sil
          </label>
        </>
      )}
    </GitModal>
  );
};
