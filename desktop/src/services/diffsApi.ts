import type { PendingDiffChange } from '../types/api';
import { requestJson } from './http';

export const diffsApi = {
  getDiffs: (workspacePath?: string, status?: number) => {
    const qs = new URLSearchParams();
    if (workspacePath) qs.set('workspacePath', workspacePath);
    if (status !== undefined) qs.set('status', String(status));
    return requestJson<PendingDiffChange[]>(`/diffs?${qs.toString()}`);
  },
  acceptDiff: (id: string) =>
    requestJson<PendingDiffChange>(`/diffs/${encodeURIComponent(id)}/accept`, { method: 'POST' }),
  rejectDiff: (id: string) =>
    requestJson<PendingDiffChange>(`/diffs/${encodeURIComponent(id)}/reject`, { method: 'POST' }),
  acceptAllDiffs: (workspacePath: string) =>
    requestJson<{ count: number }>('/diffs/accept-all', { method: 'POST', body: JSON.stringify({ workspacePath }) }),
  rejectAllDiffs: (workspacePath: string) =>
    requestJson<{ count: number }>('/diffs/reject-all', { method: 'POST', body: JSON.stringify({ workspacePath }) })
};
