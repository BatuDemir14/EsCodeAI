import React from 'react';
import { useBackgroundJobsStore } from '../backgroundJobsStore';
import { useBackgroundJobPolling } from '../useBackgroundJobPolling';
import { BackgroundJobCard } from './BackgroundJobCard';

/** The background jobs (each in a worktree of its own), refreshed while shown. */
export const BackgroundJobsSection: React.FC = () => {
  useBackgroundJobPolling();
  const jobs = useBackgroundJobsStore((s) => s.jobs);
  const notices = useBackgroundJobsStore((s) => s.notices);
  const busy = useBackgroundJobsStore((s) => s.busy);
  const visible = jobs.filter((j) => !j.cleanedUp || notices[j.id]);
  if (visible.length === 0) return null;

  const store = useBackgroundJobsStore.getState();
  return (
    <section aria-label="Arka plan işleri" style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
      <div style={{ fontSize: 11, fontWeight: 600, color: 'var(--text-muted)', textTransform: 'uppercase' }}>
        Arka plan işleri
      </div>
      {visible.map((job) => (
        <BackgroundJobCard
          key={job.id}
          job={job}
          notice={notices[job.id]}
          busy={Boolean(busy[job.id])}
          onCancel={() => void store.cancel(job.id)}
          onAnswer={(approvalId, decision) => void store.answer(approvalId, decision)}
        />
      ))}
    </section>
  );
};
