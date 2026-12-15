import type { CodeGraphAskEvent, CodeGraphAskRequest, CodeGraphAskResponse } from '../features/codeGraph/ask/types';
import type { CodeGraph, CodeGraphRequest, CodeGraphTarget } from '../features/codeGraph/types';
import type { CodeIndexStatus } from '../features/codeIndex/types';
import { apiFetch, requestJson } from './http';
import { readSseStream } from './sse';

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
    }),
  /**
   * The same question answered as a stream: `onEvent` gets the context, the text as the model writes it, and the
   * final response, which is also returned. Aborting `signal` cancels the model call on the backend.
   */
  askStream: async (
    where: CodeGraphTarget,
    request: CodeGraphAskRequest,
    onEvent: (event: CodeGraphAskEvent) => void,
    signal?: AbortSignal
  ): Promise<CodeGraphAskResponse> => {
    const res = await apiFetch('/index/graph/ask/stream', {
      method: 'POST',
      body: JSON.stringify({ ...where, ...request }),
      signal
    });
    if (!res.ok || !res.body) throw new Error((await res.text()) || `HTTP ${res.status}`);
    let response: CodeGraphAskResponse | null = null;
    await readSseStream<CodeGraphAskEvent>(res.body, (event) => {
      if (event.type === 'done' && event.response) response = event.response;
      onEvent(event);
    });
    if (!response) throw new Error('Yanıt akışı tamamlanmadan kesildi.');
    return response;
  }
};
