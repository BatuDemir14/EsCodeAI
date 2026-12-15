import type { CodeSearchHit, WorkspaceNode } from '../types/api';
import { requestJson } from './http';

export const workspaceApi = {
  getTree: (workspacePath: string) =>
    requestJson<WorkspaceNode>(`/workspace/tree?workspacePath=${encodeURIComponent(workspacePath)}`),
  readFile: (workspacePath: string, path: string) =>
    requestJson<{ path: string; content: string }>(
      `/workspace/file?workspacePath=${encodeURIComponent(workspacePath)}&path=${encodeURIComponent(path)}`
    ),
  writeFile: (workspacePath: string, path: string, content: string) =>
    requestJson<{ saved: boolean; path: string }>('/workspace/file', {
      method: 'PUT',
      body: JSON.stringify({ workspacePath, path, content })
    }),
  createFolder: (workspacePath: string, path: string) =>
    requestJson<{ created: boolean }>('/workspace/folder', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, path })
    }),
  renamePath: (workspacePath: string, oldPath: string, newPath: string) =>
    requestJson<{ renamed: boolean }>('/workspace/rename', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, oldPath, newPath })
    }),
  deletePath: (workspacePath: string, path: string) =>
    requestJson<{ deleted: boolean }>(
      `/workspace/path?workspacePath=${encodeURIComponent(workspacePath)}&path=${encodeURIComponent(path)}`,
      { method: 'DELETE' }
    ),
  searchCode: (workspacePath: string, query: string) =>
    requestJson<CodeSearchHit[]>(
      `/workspace/search?workspacePath=${encodeURIComponent(workspacePath)}&query=${encodeURIComponent(query)}`
    ),
  browseFolders: (path?: string) =>
    requestJson<{
      currentPath: string;
      parentPath?: string | null;
      directories: { name: string; fullPath: string }[];
      drives: { name: string; fullPath: string }[];
    }>(`/workspace/browse${path ? `?path=${encodeURIComponent(path)}` : ''}`)
};
