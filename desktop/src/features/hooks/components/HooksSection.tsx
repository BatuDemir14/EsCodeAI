import React, { useCallback, useEffect, useState } from 'react';
import { hooksApi } from '../../../services/hooksApi';
import type { HookDto, HookFileDto, HookList } from '../../../types/hooks';
import { useWorkspaceStore } from '../../explorer/store';
import { hookArgv } from '../displaySafe';
import { HOOK_EVENT_LABELS, HOOK_SOURCE_LABELS, hookRunSummary } from '../hookLabels';
import { HookArgv } from './HookArgv';
import { HookApprovalDialog } from './HookApprovalDialog';

const HookRow: React.FC<{ hook: HookDto; onToggle: (enabled: boolean) => void }> = ({ hook, onToggle }) => (
  <li className="hook-row" data-enabled={hook.enabled ? 'true' : 'false'}>
    <label className="hook-row-toggle">
      <input
        type="checkbox"
        checked={hook.enabled}
        onChange={(e) => onToggle(e.target.checked)}
        aria-label={`${hookArgv(hook)
          .map((a) => JSON.stringify(a))
          .join(' ')} etkin`}
      />
      <strong>{HOOK_EVENT_LABELS[hook.event] ?? hook.event}</strong>
      <span className="hook-row-matcher">{hook.matcher ? `araç: ${hook.matcher}` : 'tüm araçlar'}</span>
    </label>
    <HookArgv hook={hook} />
    {hook.lastRun ? (
      <div className="hook-last-run" data-outcome={hook.lastRun.outcome}>
        Son çalışma: {hookRunSummary(hook.lastRun)}
        {hook.lastRun.message ? <pre className="hook-run-message">{hook.lastRun.message}</pre> : null}
      </div>
    ) : (
      <div className="hook-last-run">Henüz çalışmadı.</div>
    )}
  </li>
);

/**
 * Settings → Hook'lar: every loaded hook with its source (kullanıcı / workspace), on/off, last run and output
 * preview, plus approval of a project's hook file. Project hooks never run until approved.
 */
export const HooksSection: React.FC = () => {
  const workspacePath = useWorkspaceStore((s) => s.workspacePath);
  const workspaceId = useWorkspaceStore((s) => s.workspaceId);
  const rootCount = useWorkspaceStore((s) => s.roots.length);
  const [list, setList] = useState<HookList | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [reviewing, setReviewing] = useState<HookFileDto | null>(null);

  const reload = useCallback(async () => {
    try {
      setList(await hooksApi.list(rootCount > 1 ? { workspaceId } : { workspacePath: workspacePath || null }));
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  }, [rootCount, workspaceId, workspacePath]);

  useEffect(() => {
    void reload();
  }, [reload]);

  const act = async (action: () => Promise<void>) => {
    try {
      await action();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
    await reload();
  };

  const files = list?.files ?? [];
  return (
    <div className="settings-section hooks-section">
      <h3>Hook'lar</h3>
      <p className="settings-help">
        Hook'lar ajan bir araç çağırmadan önce/sonra, mesaj gönderildiğinde ve tur bitince çalışan komutlardır.
        Kullanıcı hook'ları uygulama verisi klasöründeki <code>hooks.json</code> dosyasından, proje hook'ları{' '}
        <code>.escode/hooks.json</code> dosyasından okunur. Proje hook'ları siz onaylayana kadar ve salt okunur modlarda
        çalışmaz. Çıkış kodu 2 aracı engeller.
      </p>
      <button className="btn" onClick={() => void reload()}>
        Yenile
      </button>
      {error && (
        <p role="alert" className="hook-error">
          {error}
        </p>
      )}
      {list && files.length === 0 && <p className="settings-help">Yüklü hook yok.</p>}
      {files.map((file) => (
        <section key={file.filePath} className="hook-file" data-source={file.source}>
          <header className="hook-file-header">
            <span className="hook-source-badge">{HOOK_SOURCE_LABELS[file.source] ?? file.source}</span>
            <code>{file.filePath}</code>
            {file.source === 'workspace' && (
              <>
                <span className="hook-approval-state" data-approved={file.approved ? 'true' : 'false'}>
                  {file.approved ? 'Onaylı' : 'Onay bekliyor (çalışmaz)'}
                </span>
                {file.approved ? (
                  <button className="btn" onClick={() => void act(() => hooksApi.revoke(file.rootPath ?? ''))}>
                    Onayı geri al
                  </button>
                ) : (
                  <button
                    className="btn btn-primary"
                    disabled={file.hooks.length === 0}
                    onClick={() => setReviewing(file)}
                  >
                    İncele ve onayla
                  </button>
                )}
              </>
            )}
          </header>
          <ul className="hook-rows">
            {file.hooks.map((hook) => (
              <HookRow
                key={hook.key}
                hook={hook}
                onToggle={(enabled) => void act(() => hooksApi.setEnabled(hook.key, enabled))}
              />
            ))}
          </ul>
        </section>
      ))}
      {list && list.problems.length > 0 && (
        <div className="hook-problems">
          <h4>Yüklenemeyen girdiler</h4>
          <ul>
            {list.problems.map((p, i) => (
              <li key={`${p.file}-${i}`}>
                <code>{p.file}</code> ({HOOK_SOURCE_LABELS[p.source as 'user' | 'workspace'] ?? p.source}): {p.message}
              </li>
            ))}
          </ul>
        </div>
      )}
      {reviewing && (
        <HookApprovalDialog
          file={reviewing}
          onClose={() => setReviewing(null)}
          onApprove={async () => {
            await hooksApi.approve(reviewing.rootPath ?? '', reviewing.fingerprint);
            setReviewing(null);
            await reload();
          }}
        />
      )}
    </div>
  );
};
