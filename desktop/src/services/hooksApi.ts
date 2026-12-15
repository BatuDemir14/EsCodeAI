import type { HookEntrySave, HookEntrySaved } from '../types/customize';
import type { HookList } from '../types/hooks';
import { requestJson } from './http';

/** Where to look for project hooks: a stored multi-root workspace by id, otherwise the open folder. */
export interface HooksTarget {
  workspaceId?: string | null;
  workspacePath?: string | null;
}

export const hooksApi = {
  /** The user's and the project's hook files; read fresh on every call. */
  list: (target: HooksTarget) => {
    const params = new URLSearchParams();
    if (target.workspaceId) params.set('workspaceId', target.workspaceId);
    else if (target.workspacePath) params.set('workspacePath', target.workspacePath);
    const query = params.toString();
    return requestJson<HookList>(`/hooks${query ? `?${query}` : ''}`);
  },
  /** Approves a project's hook file; refused (409) when it changed since `fingerprint` was shown. */
  approve: (workspaceRoot: string, fingerprint: string) =>
    requestJson<void>('/hooks/approve', { method: 'POST', body: JSON.stringify({ workspaceRoot, fingerprint }) }),
  revoke: (workspaceRoot: string) =>
    requestJson<void>('/hooks/revoke', { method: 'POST', body: JSON.stringify({ workspaceRoot, fingerprint: null }) }),
  setEnabled: (key: string, enabled: boolean) =>
    requestJson<void>('/hooks/enabled', { method: 'POST', body: JSON.stringify({ key, enabled }) }),
  /** Adds a hook or replaces `replaceKey`; a project file then needs a new approval before its hooks run. */
  saveEntry: (entry: HookEntrySave) =>
    requestJson<HookEntrySaved>('/hooks/entries', { method: 'POST', body: JSON.stringify(entry) }),
  deleteEntry: (source: HookEntrySave['source'], workspaceRoot: string | null, key: string) =>
    requestJson<void>('/hooks/entries/delete', { method: 'POST', body: JSON.stringify({ source, workspaceRoot, key }) })
};
