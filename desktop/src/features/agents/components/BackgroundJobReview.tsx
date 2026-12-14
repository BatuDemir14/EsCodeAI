import React, { useEffect, useState } from 'react';
import { FileDiff, GitMerge, GitBranch, Trash2 } from 'lucide-react';
import type { BackgroundJob } from '../../../types/backgroundJobs';
import { useBackgroundJobsStore } from '../backgroundJobsStore';
import { canDiscard, canReview, isUnsafe } from '../jobStatus';

const STATUS_TEXT: Record<string, string> = { A: 'eklendi', M: 'değişti', D: 'silindi', T: 'türü değişti' };

/**
 * Review of a finished job: the files it changed (each opens the editor's diff view against the base commit) and the
 * decisions, each confirmed first: apply to the current branch (merge or squash), keep as a branch, or discard.
 */
export const BackgroundJobReview: React.FC<{ job: BackgroundJob; busy: boolean }> = ({ job, busy }) => {
  const changes = useBackgroundJobsStore((s) => s.changes[job.id]);
  const store = useBackgroundJobsStore.getState();
  const [squash, setSquash] = useState(false);
  const reviewable = canReview(job);
  const unsafe = isUnsafe(job);

  useEffect(() => {
    if (reviewable) void useBackgroundJobsStore.getState().loadChanges(job.id);
  }, [job.id, job.resultCommit, reviewable]);

  const apply = () => {
    const how = squash ? 'tek bir commit olarak (squash)' : 'birleştirme commit’i ile';
    if (window.confirm(`'${job.branchName}' dalındaki değişiklikler mevcut dalınıza ${how} uygulansın mı?`)) {
      void store.merge(job.id, squash);
    }
  };
  const keep = () => {
    if (window.confirm(`Çalışma kopyası silinsin, değişiklikler '${job.branchName}' dalında kalsın mı?`)) {
      void store.keepBranch(job.id);
    }
  };
  const discard = () => {
    if (window.confirm('İş atılsın mı? Çalışma kopyası ve dalı silinir; bu geri alınamaz.')) {
      void store.discard(job.id);
    }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
      {reviewable && changes && (
        <div aria-label="Değişen dosyalar" style={{ display: 'flex', flexDirection: 'column', gap: 3, fontSize: 12 }}>
          {changes.length === 0 && <div style={{ color: 'var(--text-muted)' }}>Bu iş hiçbir dosyayı değiştirmedi.</div>}
          {changes.map((c) => (
            <button
              key={c.path}
              className="btn"
              style={{ justifyContent: 'space-between', padding: '2px 6px', fontSize: 11.5 }}
              onClick={() => void store.openDiff(job.id, c.path)}
              title="Temel commit'e göre farkı editörde göster"
            >
              <span style={{ display: 'inline-flex', gap: 5, alignItems: 'center' }}>
                <FileDiff size={12} /> {c.path}
              </span>
              <span style={{ fontFamily: 'var(--font-mono)' }}>
                {STATUS_TEXT[c.status] ?? c.status} {c.isBinary ? '(ikili)' : `+${c.addedLines} -${c.removedLines}`}
              </span>
            </button>
          ))}
        </div>
      )}

      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, alignItems: 'center' }}>
        {reviewable && !unsafe && (changes?.length ?? 0) > 0 && (
          <>
            <button className="btn btn-primary" disabled={busy} onClick={apply}>
              <GitMerge size={12} /> Değişiklikleri çalışma klasörüme uygula
            </button>
            <label style={{ fontSize: 11, display: 'inline-flex', gap: 4, alignItems: 'center' }}>
              <input type="checkbox" checked={squash} onChange={(e) => setSquash(e.target.checked)} disabled={busy} />
              Tek commit (squash)
            </label>
          </>
        )}
        {reviewable && !unsafe && (
          <button className="btn" disabled={busy} onClick={keep}>
            <GitBranch size={12} /> Dal olarak bırak
          </button>
        )}
        {canDiscard(job) && (
          <button className="btn btn-danger" disabled={busy} onClick={discard}>
            <Trash2 size={12} /> At
          </button>
        )}
      </div>
    </div>
  );
};
