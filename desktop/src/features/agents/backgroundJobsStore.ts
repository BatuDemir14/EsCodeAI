import { create } from 'zustand';
import { backgroundJobsApi } from '../../services/backgroundJobsApi';
import { terminalApi } from '../../services/terminalApi';
import { showToast } from '../../shared/stores/toastStore';
import type { BackgroundJob, JobFileChange, StartBackgroundJobRequest } from '../../types/backgroundJobs';
import { detectLanguage } from '../editor/language';
import { useEditorStore } from '../editor/store';
import { isBackgroundJob } from './jobStatus';

export interface JobNotice {
  text: string;
  conflictingFiles: string[];
  isError: boolean;
}

export type ApprovalDecision = 'approve' | 'allow_session' | 'allow_always' | 'reject';

export interface BackgroundJobsState {
  jobs: BackgroundJob[];
  changes: Record<string, JobFileChange[]>;
  notices: Record<string, JobNotice>;
  busy: Record<string, boolean>;
  refresh: () => Promise<void>;
  start: (request: StartBackgroundJobRequest) => Promise<{ ok: boolean; message: string }>;
  loadChanges: (id: string) => Promise<void>;
  openDiff: (id: string, path: string) => Promise<void>;
  cancel: (id: string) => Promise<void>;
  merge: (id: string, squash: boolean) => Promise<void>;
  keepBranch: (id: string) => Promise<void>;
  discard: (id: string) => Promise<void>;
  answer: (approvalId: string, decision: ApprovalDecision) => Promise<void>;
}

const errorText = (e: unknown) => (e instanceof Error ? e.message : String(e));

export const useBackgroundJobsStore = create<BackgroundJobsState>((set, get) => {
  /** Runs one action of a job, shows its outcome on the card and reloads the list. */
  const act = async (
    id: string,
    run: () => Promise<{ success: boolean; message: string; conflictingFiles: string[] }>
  ) => {
    set((s) => ({ busy: { ...s.busy, [id]: true } }));
    try {
      const result = await run();
      set((s) => ({
        notices: {
          ...s.notices,
          [id]: { text: result.message, conflictingFiles: result.conflictingFiles, isError: !result.success }
        }
      }));
      if (result.success) showToast(result.message);
    } catch (e) {
      set((s) => ({ notices: { ...s.notices, [id]: { text: errorText(e), conflictingFiles: [], isError: true } } }));
    } finally {
      set((s) => ({ busy: { ...s.busy, [id]: false } }));
      await get().refresh();
    }
  };

  return {
    jobs: [],
    changes: {},
    notices: {},
    busy: {},

    refresh: async () => {
      try {
        const all = await backgroundJobsApi.getJobs();
        set({ jobs: all.filter(isBackgroundJob) });
      } catch {
        // The backend may be restarting; the next poll tries again.
      }
    },

    start: async (request) => {
      try {
        const result = await backgroundJobsApi.start(request);
        await get().refresh();
        return { ok: result.success, message: result.message };
      } catch (e) {
        return { ok: false, message: errorText(e) };
      }
    },

    loadChanges: async (id) => {
      try {
        const files = await backgroundJobsApi.getChanges(id);
        set((s) => ({ changes: { ...s.changes, [id]: files } }));
      } catch (e) {
        set((s) => ({ notices: { ...s.notices, [id]: { text: errorText(e), conflictingFiles: [], isError: true } } }));
      }
    },

    openDiff: async (id, path) => {
      try {
        const file = await backgroundJobsApi.getFile(id, path);
        const job = get().jobs.find((j) => j.id === id);
        useEditorStore.getState().showDiffView({
          title: `Arka plan işi: ${job?.name ?? id} — ${path}`,
          original: file.tooLarge ? '(Dosya inceleme için çok büyük)' : (file.original ?? ''),
          modified: file.tooLarge ? '(Dosya inceleme için çok büyük)' : (file.modified ?? ''),
          language: detectLanguage(path)
        });
      } catch (e) {
        showToast(errorText(e));
      }
    },

    cancel: async (id) => {
      await backgroundJobsApi.cancel(id);
      await get().refresh();
    },

    merge: (id, squash) => {
      const job = get().jobs.find((j) => j.id === id);
      return act(id, () => backgroundJobsApi.merge(id, squash, job?.resultCommit));
    },
    keepBranch: (id) => act(id, () => backgroundJobsApi.keepBranch(id)),
    discard: (id) => act(id, () => backgroundJobsApi.discard(id)),

    answer: async (approvalId, decision) => {
      await terminalApi.resolveTerminalApproval(approvalId, decision);
      await get().refresh();
    }
  };
});
