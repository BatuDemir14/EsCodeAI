import type { CodeSearchHit, Workspace, WorkspaceNode } from '../types/api';
import { requestJson } from './http';

const id = encodeURIComponent;

/** Query for the workspace/* endpoints: a workspace, and optionally one of its roots. */
function target(workspaceId: string, rootId?: string): string {
  return `workspaceId=${id(workspaceId)}${rootId ? `&rootId=${id(rootId)}` : ''}`;
}

/**
 * Multi-root workspaces. With a `rootId` a path is relative to that root; without one it is a
 * `rootName:relative/path` address.
 */
export const workspacesApi = {
  list: () => requestJson<Workspace[]>('/workspaces'),
  get: (workspaceId: string) => requestJson<Workspace>(`/workspaces/${id(workspaceId)}`),
  create: (paths: string[], name?: string) =>
    requestJson<Workspace>('/workspaces', { method: 'POST', body: JSON.stringify({ name, paths }) }),
  /** The single-root workspace of a folder (created when missing); it becomes the active workspace. */
  open: (path: string) =>
    requestJson<Workspace>('/workspaces/open', { method: 'POST', body: JSON.stringify({ path }) }),
  remove: (workspaceId: string) => requestJson<void>(`/workspaces/${id(workspaceId)}`, { method: 'DELETE' }),
  addRoot: (workspaceId: string, path: string, name?: string) =>
    requestJson<Workspace>(`/workspaces/${id(workspaceId)}/roots`, {
      method: 'POST',
      body: JSON.stringify({ path, name })
    }),
  removeRoot: (workspaceId: string, rootId: string) =>
    requestJson<Workspace>(`/workspaces/${id(workspaceId)}/roots/${id(rootId)}`, { method: 'DELETE' }),

  /** Without `rootId`: a container node whose children are the root trees. With it: that root's tree. */
  getTree: (workspaceId: string, rootId?: string) =>
    requestJson<WorkspaceNode>(`/workspace/tree?${target(workspaceId, rootId)}`),
  readFile: (workspaceId: string, path: string, rootId?: string) =>
    requestJson<{ path: string; content: string; rootId: string; rootName: string }>(
      `/workspace/file?${target(workspaceId, rootId)}&path=${id(path)}`
    ),
  writeFile: (workspaceId: string, path: string, content: string, rootId?: string) =>
    requestJson<{ saved: boolean; path: string; rootId: string; rootName: string }>('/workspace/file', {
      method: 'PUT',
      body: JSON.stringify({ workspaceId, rootId, path, content })
    }),
  searchCode: (workspaceId: string, query: string, rootId?: string) =>
    requestJson<CodeSearchHit[]>(`/workspace/search?${target(workspaceId, rootId)}&query=${id(query)}`)
};
