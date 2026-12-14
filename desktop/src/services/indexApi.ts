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
    (await requestJson<CodeIndexStatus[]>(`/index?${target(rootPath)}`, { method: 'DELETE' }))[0]
};
