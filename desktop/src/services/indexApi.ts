import type { CodeGraphAskRequest, CodeGraphAskResponse } from '../features/codeGraph/ask/types';
import type { CodeGraph, CodeGraphRequest, CodeGraphTarget } from '../features/codeGraph/types';
import type { CodeIndexStatus } from '../features/codeIndex/types';
import { requestJson } from './http';

const target = (rootPath: string) => `workspacePath=${encodeURIComponent(rootPath)}`;

/** Code index of one project folder. Builds run in the background; poll `status` for progress. */
export const indexApi = {
  status: async (rootPath: string) => (await requestJson<CodeIndexStatus[]>(`/index/status?${target(rootPath)}`))[0],
  /** Queues a build. `force` re-extracts every file instead of only the changed ones. */
  build: async (rootPath: string, force: boolean) =>
    (
      await requestJson<CodeIndexStatus[]>('/index/build', {
        method: 'POST',
        body: JSON.stringify({ workspacePath: rootPath, force })
      })
    )[0],
  remove: async (rootPath: string) =>
    (await requestJson<CodeIndexStatus[]>(`/index?${target(rootPath)}`, { method: 'DELETE' }))[0],
  /**
   * The layered sub-graph around a concept (`query`) or one file (`nodeId`), over all roots of the target
   * taken as one graph. Read-only.
   */
  graph: (where: CodeGraphTarget, request: CodeGraphRequest) => {
    const params = new URLSearchParams(where);
    if (request.query) params.set('query', request.query);
    if (request.nodeId) params.set('nodeId', request.nodeId);
    if (request.depth) params.set('depth', String(request.depth));
    if (request.maxNodes) params.set('maxNodes', String(request.maxNodes));
    if (request.direction) params.set('direction', request.direction);
    return requestJson<CodeGraph>(`/index/graph?${params.toString()}`);
  },
  /**
   * Asks the chosen model about the graph around a selected file (`nodeId`) or the search (`query`). Read-only:
   * the backend reads the index and source and calls the model once. Expected failures come back as a status.
   */
  ask: (where: CodeGraphTarget, request: CodeGraphAskRequest) =>
    requestJson<CodeGraphAskResponse>('/index/graph/ask', {
      method: 'POST',
      body: JSON.stringify({ ...where, ...request })
    })
};
