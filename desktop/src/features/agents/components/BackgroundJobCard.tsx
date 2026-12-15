import React from 'react';
import { GitBranch, XCircle } from 'lucide-react';
import type { PendingTerminalApproval } from '../../../types/api';
import type { BackgroundJob } from '../../../types/backgroundJobs';
import { ApprovalPrompt } from '../../chat/components/ApprovalPrompt';
import type { JobNotice } from '../backgroundJobsStore';
import { isActive, jobStatusLabel, stopReasonText } from '../jobStatus';
import { BackgroundJobReview } from './BackgroundJobReview';

export interface BackgroundJobCardProps {
  job: BackgroundJob;
  notice?: JobNotice;
  busy: boolean;
  onCancel: () => void;
  onAnswer: (approvalId: string, decision: 'approve' | 'allow_session' | 'allow_always' | 'reject') => void;
}

function toApproval(job: BackgroundJob): PendingTerminalApproval | null {
  const pending = job.pendingApproval;
  if (!pending) return null;
  // edit/delete (issue #52) keep their kind so the one-time-only guarded card is shown.
  const known = ['mcp', 'web', 'edit', 'delete'] as const;
  const kind = known.find((k) => k === pending.kind) ?? 'terminal';
  return {
    approvalId: pending.approvalId,
    command: pending.command,
    workingDirectory: pending.workingDirectory,
    reason: pending.reason,
    kind
  };
}

/** One background job: status, branch, live log, a pending question, and once it finished its review actions. */
export const BackgroundJobCard: React.FC<BackgroundJobCardProps> = ({ job, notice, busy, onCancel, onAnswer }) => {
  const approval = toApproval(job);
  const stopText = stopReasonText(job);
  return (
    <div className="setting-card" style={{ padding: 10, gap: 6 }} data-testid={`background-job-${job.id}`}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 6 }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 5, fontWeight: 600, minWidth: 0 }}>
          <GitBranch size={13} color="var(--accent)" />
          <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{job.name}</span>
        </div>
        <span className="chip" role="status">
          {jobStatusLabel(job)}
        </span>
      </div>

      <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>
        {job.rootName ? `Kök: ${job.rootName} · ` : ''}Dal: <code>{job.branchName}</code> · Token: {job.totalTokens}
      </div>
      {stopText && <div style={{ fontSize: 11, color: 'var(--warning, #f59e0b)' }}>{stopText}</div>}
      {job.resultSummary && !isActive(job) && (
        <div style={{ fontSize: 11.5, color: 'var(--text-secondary)', whiteSpace: 'pre-wrap' }}>
          {job.resultSummary}
        </div>
      )}

      {job.logs.length > 0 && (
        <div
          aria-label="İş günlüğü"
          style={{
            fontSize: 10.5,
            fontFamily: 'var(--font-mono)',
            color: 'var(--text-secondary)',
            maxHeight: 90,
            overflowY: 'auto'
          }}
        >
          {job.logs.slice(-8).map((line, i) => (
            <div key={i}>{line}</div>
          ))}
        </div>
      )}

      {/* The pending question sits below the log, as in the chat: last, where the eye ends up. */}
      {approval && (
        <ApprovalPrompt approval={approval} onResolve={(decision) => onAnswer(approval.approvalId, decision)} />
      )}

      {isActive(job) && (
        <button className="btn btn-danger" style={{ alignSelf: 'flex-start', padding: '2px 8px' }} onClick={onCancel}>
          <XCircle size={12} /> Durdur
        </button>
      )}

      {notice && (
        <div
          role={notice.isError ? 'alert' : 'status'}
          style={{ fontSize: 11.5, color: notice.isError ? 'var(--danger, #f87171)' : 'var(--success)' }}
        >
          {notice.text}
          {notice.conflictingFiles.length > 0 && (
            <ul style={{ margin: '4px 0 0 16px', padding: 0 }}>
              {notice.conflictingFiles.map((f) => (
                <li key={f}>
                  <code>{f}</code>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}

      {!job.cleanedUp && !isActive(job) && <BackgroundJobReview job={job} busy={busy} />}
    </div>
  );
};
