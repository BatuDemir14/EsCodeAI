import { JobIsolation, JobReview, JobStatus, type BackgroundJob } from '../../types/backgroundJobs';

const STATUS_LABELS: Record<number, string> = {
  [JobStatus.Pending]: 'Bekliyor',
  [JobStatus.Running]: 'Çalışıyor',
  [JobStatus.WaitingForApproval]: 'Onay bekliyor',
  [JobStatus.Paused]: 'Durduruldu',
  [JobStatus.Completed]: 'Tamamlandı',
  [JobStatus.Failed]: 'Başarısız',
  [JobStatus.Cancelled]: 'İptal edildi',
  [JobStatus.Queued]: 'Sırada',
  [JobStatus.Interrupted]: 'Yarıda kaldı'
};

const STOP_REASONS: Record<string, string> = {
  time_limit: 'Süre sınırına ulaştı.',
  token_budget: 'Token bütçesi doldu.',
  tampered: 'Çalışma kopyasının .git bağlantısı değiştirilmiş; yalnızca atılabilir.',
  unsafe_attributes: 'Tanımsız Git öznitelik sürücüleri bulundu; yalnızca atılabilir.',
  round_limit: 'Tur sınırına ulaştı.',
  tool_call_limit: 'Araç çağrısı sınırına ulaştı.'
};

export function isBackgroundJob(job: BackgroundJob): boolean {
  return job.isolation === JobIsolation.Worktree;
}

/** Status shown on the job card; a decided job shows the decision instead. */
export function jobStatusLabel(job: BackgroundJob): string {
  if (job.reviewState === JobReview.Merged) return 'Uygulandı';
  if (job.reviewState === JobReview.KeptAsBranch) return 'Dal olarak bırakıldı';
  if (job.reviewState === JobReview.Discarded) return 'Atıldı';
  return STATUS_LABELS[job.status] ?? 'Bilinmiyor';
}

export function stopReasonText(job: BackgroundJob): string | null {
  return job.stopReason ? (STOP_REASONS[job.stopReason] ?? null) : null;
}

/** Queued, running or waiting for an answer. */
export function isActive(job: BackgroundJob): boolean {
  const s = job.status as number;
  return (
    s === JobStatus.Queued || s === JobStatus.Running || s === JobStatus.WaitingForApproval || s === JobStatus.Pending
  );
}

/** Finished with a result the user still has to decide about. */
export function canReview(job: BackgroundJob): boolean {
  return !isActive(job) && job.reviewState === JobReview.Open && !job.cleanedUp && Boolean(job.resultCommit);
}

/** A safety check failed: the result may only be thrown away. */
export function isUnsafe(job: BackgroundJob): boolean {
  return job.stopReason === 'tampered' || job.stopReason === 'unsafe_attributes';
}

export function canDiscard(job: BackgroundJob): boolean {
  return !job.cleanedUp && job.reviewState !== JobReview.Merged;
}
