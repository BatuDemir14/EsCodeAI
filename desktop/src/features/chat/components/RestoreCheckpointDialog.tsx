import React, { useEffect, useId, useRef, useState } from 'react';
import { History, X } from 'lucide-react';
import type { CheckpointChange, CheckpointRestoreMode, CheckpointRootChanges } from '../../../types/checkpoints';
import { useCheckpointStore } from '../checkpointStore';

const CHANGE_LABEL: Record<CheckpointChange, string> = {
  modify: 'Eski içeriğine dönecek',
  delete: 'Silinecek',
  recreate: 'Yeniden oluşturulacak'
};

const SKIP_LABEL: Record<string, string> = {
  'exists-untracked': 'yerinde yok sayılan bir dosya var',
  'ignored-at-checkpoint': 'o anda yok sayılıyordu',
  'nested-repository': 'iç içe Git deposu',
  protected: 'korunan dosya',
  blocked: 'yolu başka bir dosya kapatıyor'
};

const RootChanges: React.FC<{ root: CheckpointRootChanges; showName: boolean }> = ({ root, showName }) => (
  <section aria-label={showName ? root.rootName : 'Değişecek dosyalar'}>
    {showName && <div style={{ fontWeight: 600, margin: '6px 0 2px' }}>{root.rootName}</div>}
    {root.files.length === 0 ? (
      <div style={{ color: 'var(--text-muted)' }}>Bu klasörde değişecek dosya yok.</div>
    ) : (
      <ul data-testid="restore-file-list" style={{ margin: 0, paddingLeft: 0, listStyle: 'none' }}>
        {root.files.map((f) => (
          <li key={f.path} data-change={f.change} style={{ display: 'flex', gap: 8, padding: '2px 0' }}>
            <code style={{ flex: 1, overflowWrap: 'anywhere' }}>{f.path}</code>
            <span style={{ color: f.change === 'delete' ? 'var(--danger, #f87171)' : 'var(--text-muted)' }}>
              {CHANGE_LABEL[f.change]}
            </span>
          </li>
        ))}
      </ul>
    )}
    {root.skipped.length > 0 && (
      <details style={{ marginTop: 4 }}>
        <summary>Dokunulmayacak {root.skipped.length} dosya</summary>
        <ul data-testid="restore-skipped-list" style={{ margin: 0, paddingLeft: 16 }}>
          {root.skipped.map((s) => (
            <li key={s.path}>
              <code>{s.path}</code> ({SKIP_LABEL[s.reason] ?? s.reason})
            </li>
          ))}
        </ul>
      </details>
    )}
  </section>
);

/**
 * Confirmation of a rewind: lists the files the backend says will change, be deleted or be recreated, and
 * offers "files only" or "files + chat". Nothing is restored until the confirm button is pressed.
 */
export const RestoreCheckpointDialog: React.FC = () => {
  const dialog = useCheckpointStore((s) => s.dialog);
  const [mode, setMode] = useState<CheckpointRestoreMode>('files');
  const cancelRef = useRef<HTMLButtonElement>(null);
  const boxRef = useRef<HTMLDivElement>(null);
  const titleId = useId();
  const open = dialog !== null;

  useEffect(() => {
    if (!open) return;
    setMode('files');
    // The safe choice has the focus: Enter right after opening cancels, it does not restore.
    cancelRef.current?.focus();
  }, [open]);

  if (!dialog) return null;
  const { preview, error, restoring } = dialog;
  const close = () => useCheckpointStore.getState().closeRestore();
  const fileCount = preview?.roots.reduce((n, r) => n + r.files.length, 0) ?? 0;
  const chatAvailable = preview?.chatRestoreAvailable ?? false;
  const nothingToDo = preview !== null && fileCount === 0 && !(mode === 'filesAndChat' && preview.messagesToDelete > 0);

  const onKeyDown = (e: React.KeyboardEvent<HTMLDivElement>) => {
    if (e.key === 'Escape') {
      e.stopPropagation();
      close();
      return;
    }
    if (e.key !== 'Tab' || !boxRef.current) return;
    // Keep the focus inside the dialog.
    const focusable = Array.from(
      boxRef.current.querySelectorAll<HTMLElement>('button:not(:disabled), input:not(:disabled), summary')
    );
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
        if (e.target === e.currentTarget) close();
      }}
    >
      <div
        ref={boxRef}
        className="setting-card"
        style={{
          width: 560,
          maxHeight: '80vh',
          display: 'flex',
          flexDirection: 'column',
          background: 'var(--bg-surface)'
        }}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
      >
        <div className="setting-row">
          <strong id={titleId} style={{ fontSize: 15, display: 'flex', alignItems: 'center', gap: 6 }}>
            <History size={16} color="var(--accent)" /> Bu mesajdan önceki duruma dön
          </strong>
          <button className="icon-btn" aria-label="Kapat" onClick={close} disabled={restoring}>
            <X size={16} />
          </button>
        </div>

        <div style={{ overflowY: 'auto', fontSize: 12, display: 'flex', flexDirection: 'column', gap: 8 }}>
          {!preview && !error && <div role="status">Değişecek dosyalar hesaplanıyor…</div>}
          {error && (
            <div role="alert" style={{ color: 'var(--danger, #f87171)' }}>
              {error}
            </div>
          )}

          {preview && (
            <>
              <div>
                {fileCount > 0
                  ? `${fileCount} dosya bu mesaj gönderilmeden önceki haline dönecek. Yok sayılan dosyalara (.gitignore, node_modules, .env…) dokunulmaz.`
                  : 'Dosyalar zaten bu noktadaki durumda.'}
              </div>
              {preview.roots.map((root) => (
                <RootChanges key={root.rootPath} root={root} showName={preview.roots.length > 1} />
              ))}
              {preview.pendingDiffsToCancel > 0 && (
                <div>
                  Bu noktadan sonra oluşan {preview.pendingDiffsToCancel} bekleyen değişiklik kaydı iptal edilecek.
                </div>
              )}

              <fieldset
                style={{ border: 'none', padding: 0, margin: 0, display: 'flex', flexDirection: 'column', gap: 4 }}
              >
                <legend style={{ fontWeight: 600, padding: 0 }}>Ne geri alınsın?</legend>
                <label style={{ display: 'flex', gap: 6, alignItems: 'baseline' }}>
                  <input
                    type="radio"
                    name="restore-mode"
                    checked={mode === 'files'}
                    onChange={() => setMode('files')}
                    disabled={restoring}
                  />
                  <span>Yalnızca dosyalar (sohbet olduğu gibi kalır)</span>
                </label>
                <label style={{ display: 'flex', gap: 6, alignItems: 'baseline' }}>
                  <input
                    type="radio"
                    name="restore-mode"
                    checked={mode === 'filesAndChat'}
                    onChange={() => setMode('filesAndChat')}
                    disabled={restoring || !chatAvailable}
                  />
                  <span>
                    Dosyalar + sohbet
                    {chatAvailable
                      ? ` (bu mesaj ve sonrasındaki ${Math.max(0, preview.messagesToDelete - 1)} mesaj silinir; silinen mesajlar geri getirilemez)`
                      : ' (bu nokta için kullanılamaz)'}
                  </span>
                </label>
              </fieldset>
              <div style={{ color: 'var(--text-muted)' }}>
                Geri yüklemeden önce şimdiki durum da kaydedilir; dosya değişikliğini sonradan geri alabilirsiniz.
              </div>
            </>
          )}
        </div>

        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, marginTop: 10 }}>
          <button ref={cancelRef} className="btn" onClick={close} disabled={restoring}>
            Vazgeç
          </button>
          <button
            className="btn btn-primary"
            onClick={() => void useCheckpointStore.getState().confirmRestore(mode)}
            disabled={!preview || restoring || nothingToDo}
          >
            {restoring ? 'Geri yükleniyor…' : 'Geri yükle'}
          </button>
        </div>
      </div>
    </div>
  );
};
