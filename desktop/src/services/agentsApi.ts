import type { AgentJob } from '../types/api';
import { requestJson } from './http';

export const agentsApi = {
  getAgentJobs: () => requestJson<AgentJob[]>('/agents/jobs'),
  cancelAgentJob: (id: string) =>
    requestJson<{ cancelled: boolean }>(`/agents/jobs/${encodeURIComponent(id)}/cancel`, { method: 'POST' })
};
