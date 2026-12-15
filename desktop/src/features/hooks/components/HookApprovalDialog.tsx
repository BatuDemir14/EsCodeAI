import React, { useState } from 'react';
import type { HookFileDto } from '../../../types/hooks';
import { hookArgv } from '../displaySafe';
import { HOOK_EVENT_LABELS } from '../hookLabels';
import { HookArgv } from './HookArgv';
import { SafeValue, anySuspicious } from './SafeValue';

export interface HookApprovalDialogProps {
  file: HookFileDto;
  onApprove: () => Promise<void>;
  onClose: () => void;
}

/**
 * Shows a project's hook file exactly as it will run (event, matcher, full command, arguments, working folder,
 * environment values from the project, time limit) before the user allows it. The approval is bound to this
 * content: any change to the file withdraws it.
 */
export const HookApprovalDialog: React.FC<HookApprovalDialogProps> = ({ file, onApprove, onClose }) => {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const suspicious = anySuspicious(
    file.hooks.flatMap((hook) => [
      ...hookArgv(hook).map((value, i) => ({ value, isProgram: i === 0 && !hook.shell })),
      { value: hook.matcher ?? '' },
      { value: hook.cwd ?? '' },
      ...Object.entries(hook.env).flatMap(([name, value]) => [{ value: name }, { value }])
    ])
  );

  const approve = async () => {
    setBusy(true);
    setError(null);
    try {
      await onApprove();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setBusy(false);
    }
  };

  return (
    <div className="modal-backdrop" role="presentation">
      <div className="hook-approval-dialog" role="dialog" aria-modal="true" aria-label="Proje hook'larını onayla">
        <h3>Proje hook'larını onayla</h3>
        <p className="hook-approval-warning">
          Bu komutlar projeden geliyor ve onaylarsanız ajan çalışırken bilgisayarınızda sizin yetkilerinizle çalışır.
          Yalnızca tanıdığınız ve güvendiğiniz komutları onaylayın. Dosya değişirse onay kendiliğinden kalkar.
        </p>
        <div className="hook-approval-meta">
          <div>
            Klasör: <code>{file.rootPath}</code>
          </div>
          <div>
            Dosya: <code>{file.filePath}</code>
          </div>
          <div>
            Parmak izi: <code>{file.fingerprint.slice(0, 16)}</code>
          </div>
        </div>
        {suspicious && (
          <p className="hook-approval-suspicious" role="note">
            Dikkat: bu tanımda görünmeyen/kontrol karakterleri, tırnak işareti veya boşluk içeren bir program adı var.
            Vurgulanan kaçış dizilerini (\u{'{'}…{'}'}) dikkatle inceleyin; gördüğünüz metin çalışacak olandan farklı
            görünebilir.
          </p>
        )}
        <ol className="hook-approval-list">
          {file.hooks.map((hook) => (
            <li key={hook.key}>
              <div>
                <strong>{HOOK_EVENT_LABELS[hook.event] ?? hook.event}</strong> ({hook.event}) · araç:{' '}
                {hook.matcher ? <SafeValue value={hook.matcher} /> : <code>tümü</code>} · zaman sınırı{' '}
                {hook.timeoutSeconds} sn
              </div>
              <div>
                Program ve argümanlar (her biri ayrı):
                <HookArgv hook={hook} />
              </div>
              <div>Çalışma klasörü: {hook.cwd ? <SafeValue value={hook.cwd} /> : <code>.</code>}</div>
              {Object.keys(hook.env).length > 0 && (
                <div>
                  Projeden gelen ortam değişkenleri:
                  <ul>
                    {Object.entries(hook.env).map(([name, value]) => (
                      <li key={name}>
                        <SafeValue value={name} /> = <SafeValue value={value} />
                      </li>
                    ))}
                  </ul>
                </div>
              )}
            </li>
          ))}
        </ol>
        {error && (
          <p role="alert" className="hook-approval-error">
            {error}
          </p>
        )}
        <div className="hook-approval-actions">
          <button className="btn" onClick={onClose} disabled={busy}>
            Vazgeç
          </button>
          <button className="btn btn-primary" onClick={() => void approve()} disabled={busy || file.hooks.length === 0}>
            Onayla
          </button>
        </div>
      </div>
    </div>
  );
};
