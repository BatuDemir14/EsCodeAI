import React, { useEffect, useId, useState } from 'react';
import { GitBranch, X } from 'lucide-react';
import { backgroundJobsApi } from '../../../services/backgroundJobsApi';
import type { WorkspaceRoot } from '../../../types/api';
import type { BackgroundRootCheck } from '../../../types/backgroundJobs';
import type { PermissionMode } from '../../../types/permissions';
import { useBackgroundJobsStore } from '../backgroundJobsStore';

export interface StartBackgroundJobDialogProps {
  initialPrompt: string;
  workspaceId: string;
  roots: WorkspaceRoot[];
  modeId: string;
  /** Permission mode of the chat (issue #55): the job runs in it. */
  permissionMode?: PermissionMode;
  providerId: string;
  modelId: string;
  onClose: (started: boolean) => void;
}

/**
 * Starts a background job from the chat: the task, the root (in a multi-root workspace) and a note that the job works
 * on a copy of the last commit, so uncommitted changes are not carried over. A root that cannot host a job (not a Git
 * repository, merge in progress…) disables the start button and shows why.
 */
export const StartBackgroundJobDialog: React.FC<StartBackgroundJobDialogProps> = ({
  initialPrompt,
  workspaceId,
  roots,
  modeId,
  permissionMode,
  providerId,
  modelId,
  onClose
}) => {
  const titleId = useId();
  const [prompt, setPrompt] = useState(initialPrompt);
  const [rootId, setRootId] = useState(roots[0]?.id ?? '');
  const [check, setCheck] = useState<BackgroundRootCheck | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [starting, setStarting] = useState(false);

  useEffect(() => {
    let alive = true;
    setCheck(null);
    if (!workspaceId) return;
    backgroundJobsApi
      .checkRoot(workspaceId, rootId || null)
      .then((result) => alive && setCheck(result))
      .catch(
        (e: unknown) =>
          alive && setCheck({ available: false, reason: e instanceof Error ? e.message : String(e), branch: null })
      );
    return () => {
      alive = false;
    };
  }, [workspaceId, rootId]);

  const start = async () => {
    setStarting(true);
    setError(null);
    const result = await useBackgroundJobsStore.getState().start({
      prompt,
      modeId,
      providerId,
      model: modelId,
      workspaceId,
      rootId: rootId || null,
      isolation: 'worktree',
      permissionMode
    });
    setStarting(false);
    if (result.ok) onClose(true);
    else setError(result.message);
  };

  const canStart = Boolean(prompt.trim()) && Boolean(check?.available) && !starting;
  return (
    <div className="modal-backdrop" role="presentation" onClick={(e) => e.target === e.currentTarget && onClose(false)}>
      <div
        className="setting-card"
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        style={{ width: 520, display: 'flex', flexDirection: 'column', gap: 10, background: 'var(--bg-surface)' }}
      >
        <div className="setting-row">
          <strong id={titleId} style={{ fontSize: 15, display: 'flex', alignItems: 'center', gap: 6 }}>
            <GitBranch size={16} color="var(--accent)" /> Arka planda çalıştır
          </strong>
          <button className="icon-btn" aria-label="Kapat" onClick={() => onClose(false)} disabled={starting}>
            <X size={16} />
          </button>
        </div>

        <label style={{ display: 'flex', flexDirection: 'column', gap: 4, fontSize: 12 }}>
          Görev
          <textarea
            value={prompt}
            onChange={(e) => setPrompt(e.target.value)}
            rows={5}
            style={{ resize: 'vertical' }}
            aria-label="Arka plan işinin görevi"
          />
        </label>

        {roots.length > 1 && (
          <label style={{ display: 'flex', flexDirection: 'column', gap: 4, fontSize: 12 }}>
            Kök klasör
            <select value={rootId} onChange={(e) => setRootId(e.target.value)} aria-label="İşin çalışacağı kök">
              {roots.map((r) => (
                <option key={r.id} value={r.id}>
                  {r.name}
                </option>
              ))}
            </select>
          </label>
        )}

        <div style={{ fontSize: 11.5, color: 'var(--text-muted)' }}>
          İş, bu kökün son commit’inden oluşturulan ayrı bir çalışma kopyasında (Git worktree) ve kendi dalında çalışır;
          klasörünüzdeki dosyalara dokunmaz. Commit edilmemiş değişiklikleriniz çalışma kopyasına taşınmaz. Sonuç, siz
          inceleyip onaylayana kadar uygulanmaz.
        </div>

        {check === null && <div role="status">Kök denetleniyor…</div>}
        {check && !check.available && (
          <div role="alert" style={{ color: 'var(--danger, #f87171)', fontSize: 12 }}>
            {check.reason}
          </div>
        )}
        {error && (
          <div role="alert" style={{ color: 'var(--danger, #f87171)', fontSize: 12 }}>
            {error}
          </div>
        )}

        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
          <button className="btn" onClick={() => onClose(false)} disabled={starting}>
            Vazgeç
          </button>
          <button className="btn btn-primary" onClick={() => void start()} disabled={!canStart}>
            {starting ? 'Başlatılıyor…' : 'Başlat'}
          </button>
        </div>
      </div>
    </div>
  );
};
