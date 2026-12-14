import type {
  BackgroundJob,
  BackgroundJobActionResponse,
  BackgroundRootCheck,
  JobFileChange,
  JobFileVersions,
  StartBackgroundJobRequest
} from '../types/backgroundJobs';
import { apiFetch, requestJson } from './http';

const job = (id: string) => `/agents/jobs/${encodeURIComponent(id)}`;

/** Background-job actions answer 409 with a body that explains what happened (conflict, refused); keep it. */
async function action(path: string, body?: unknown): Promise<BackgroundJobActionResponse> {
  const res = await apiFetch(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) });
  const text = await res.text();
  let parsed: Partial<BackgroundJobActionResponse> & { error?: string } = {};
  try {
    parsed = text ? JSON.parse(text) : {};
  } catch {
    parsed = { error: text };
  }
  if (res.ok || res.status === 409) {
    return {
      success: Boolean(parsed.success),
      message: parsed.message ?? parsed.error ?? '',
      job: parsed.job ?? null,
      conflictingFiles: parsed.conflictingFiles ?? []
    };
  }
  throw new Error(parsed.error ?? `İstek başarısız (${res.status})`);
}

export const backgroundJobsApi = {
  getJobs: () => requestJson<BackgroundJob[]>('/agents/jobs'),
  checkRoot: (workspaceId: string, rootId?: string | null) => {
    const qs = new URLSearchParams({ workspaceId });
    if (rootId) qs.set('rootId', rootId);
    return requestJson<BackgroundRootCheck>(`/agents/jobs/root-check?${qs.toString()}`);
  },
  start: (request: StartBackgroundJobRequest) => action('/agents/jobs', request),
  cancel: (id: string) => requestJson<{ cancelled: boolean }>(`${job(id)}/cancel`, { method: 'POST' }),
  getChanges: (id: string) => requestJson<JobFileChange[]>(`${job(id)}/changes`),
  getFile: (id: string, path: string) =>
    requestJson<JobFileVersions>(`${job(id)}/file?path=${encodeURIComponent(path)}`),
  merge: (id: string, squash: boolean, reviewedCommit: string | null | undefined) =>
    action(`${job(id)}/merge`, { squash, reviewedCommit }),
  keepBranch: (id: string) => action(`${job(id)}/keep-branch`),
  discard: (id: string) => action(`${job(id)}/discard`)
};
