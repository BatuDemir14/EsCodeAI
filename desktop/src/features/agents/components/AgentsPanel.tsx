import React from 'react';
import { Bot, XCircle } from 'lucide-react';
import { SidebarPanel } from '../../../shared/ui/SidebarPanel';
import type { BackgroundJob } from '../../../types/backgroundJobs';
import { isBackgroundJob } from '../jobStatus';
import { useAgentsStore } from '../store';
import { BackgroundJobsSection } from './BackgroundJobsSection';
import { NewBackgroundJobButton } from './NewBackgroundJobButton';

export const AGENT_JOB_STATUS_LABELS = [
  'Pending',
  'Running',
  'Waiting',
  'Paused',
  'Completed',
  'Failed',
  'Cancelled',
  'Queued',
  'Interrupted'
];
const statusLabels = AGENT_JOB_STATUS_LABELS;

export const AgentsPanel: React.FC = () => {
  const agentJobs = useAgentsStore((s) => s.agentJobs).filter((j) => !isBackgroundJob(j as BackgroundJob));
  const agents = useAgentsStore.getState();

  return (
    <SidebarPanel title="Multi-Agent Manager">
      <div className="sidebar-body" style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        <NewBackgroundJobButton />
        <BackgroundJobsSection />
        {agentJobs.length === 0 ? (
          <div style={{ color: 'var(--text-muted)', padding: 10 }}>
            Henüz çalışan bir ajan yok. Agent veya Multitask modunda bir görev verdiğinizde alt ajanlar burada canlı
            görünür; “Yeni arka plan işi” ile bir görevi ayrı bir çalışma kopyasında arka planda da başlatabilirsiniz.
          </div>
        ) : (
          agentJobs.map((job) => (
            <div key={job.id} className="setting-card" style={{ padding: 10, gap: 6 }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: 5, fontWeight: 600 }}>
                  <Bot size={13} color="var(--accent)" />
                  <span>{job.name}</span>
                </div>
                <span className="chip">{statusLabels[job.status] ?? 'Unknown'}</span>
              </div>
              <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>
                Role: {job.role} · Model: {job.modelId} · Tokens: {job.totalTokens}
              </div>
              {job.modifiedFiles.length > 0 && (
                <div style={{ fontSize: 11, color: 'var(--success)' }}>Modified: {job.modifiedFiles.join(', ')}</div>
              )}
              {job.logs.length > 0 && (
                <div
                  style={{
                    fontSize: 10.5,
                    fontFamily: 'var(--font-mono)',
                    color: 'var(--text-secondary)',
                    maxHeight: 70,
                    overflowY: 'auto'
                  }}
                >
                  {job.logs.slice(-4).map((l, i) => (
                    <div key={i}>{l}</div>
                  ))}
                </div>
              )}
              {job.status === 1 && (
                <button
                  className="btn btn-danger"
                  style={{ alignSelf: 'flex-start', padding: '2px 8px' }}
                  onClick={() => agents.cancelJob(job.id)}
                >
                  <XCircle size={12} /> Ajanı durdur
                </button>
              )}
            </div>
          ))
        )}
      </div>
    </SidebarPanel>
  );
};
