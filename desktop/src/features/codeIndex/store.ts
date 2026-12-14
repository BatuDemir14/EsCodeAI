import { create } from 'zustand';
import { indexApi } from '../../services/indexApi';
import { errorMessage } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';
import type { CodeIndexStatus } from './types';

export const INDEX_POLL_MS = 1000;

let pollTimer: ReturnType<typeof setTimeout> | null = null;

const isBusy = (status: CodeIndexStatus | undefined) => status?.state === 'queued' || status?.state === 'indexing';

export interface CodeIndexStoreState {
  /** Index status per root folder path. A root that was not asked about yet has no entry. */
  byRoot: Record<string, CodeIndexStatus>;
  /** Loads the status of the given roots and keeps polling while any of them is being indexed. */
  load: (rootPaths: string[]) => Promise<void>;
  /** Starts a build in the background. `force` rebuilds from scratch. */
  build: (rootPath: string, force: boolean) => Promise<void>;
  remove: (rootPath: string) => Promise<void>;
}

export const useCodeIndexStore = create<CodeIndexStoreState>((set, get) => {
  const put = (rootPath: string, status: CodeIndexStatus) =>
    set((s) => ({ byRoot: { ...s.byRoot, [rootPath]: status } }));

  const schedulePoll = (rootPaths: string[]) => {
    if (pollTimer) clearTimeout(pollTimer);
    pollTimer = null;
    if (!rootPaths.some((p) => isBusy(get().byRoot[p]))) return;
    pollTimer = setTimeout(() => void get().load(rootPaths), INDEX_POLL_MS);
  };

  return {
    byRoot: {},

    load: async (rootPaths) => {
      try {
        const statuses = await Promise.all(rootPaths.map((p) => indexApi.status(p)));
        set((s) => {
          const byRoot = { ...s.byRoot };
          rootPaths.forEach((p, i) => (byRoot[p] = statuses[i]));
          return { byRoot };
        });
      } catch {
        // The backend may not be up yet; the next refresh asks again.
      }
      schedulePoll(rootPaths);
    },

    build: async (rootPath, force) => {
      try {
        put(rootPath, await indexApi.build(rootPath, force));
        schedulePoll(Object.keys(get().byRoot));
      } catch (err: unknown) {
        showToast(`İndeksleme başlatılamadı: ${errorMessage(err)}`);
      }
    },

    remove: async (rootPath) => {
      try {
        put(rootPath, await indexApi.remove(rootPath));
        showToast('Kod indeksi silindi.');
      } catch (err: unknown) {
        showToast(`İndeks silinemedi: ${errorMessage(err)}`);
      }
    }
  };
});

/** Stops the status polling (tests, workspace switch). */
export function stopCodeIndexPolling(): void {
  if (pollTimer) clearTimeout(pollTimer);
  pollTimer = null;
}
