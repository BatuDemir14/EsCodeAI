import { create } from 'zustand';
import { apiClient } from '../../services/apiClient';
import { showToast } from '../../shared/stores/toastStore';
import type { GitCommandOutput, GitStashEntry } from '../../types/gitStash';
import { useWorkspaceStore } from '../explorer/store';
import { reportGitError } from './errorStore';

const ws = () => useWorkspaceStore.getState().workspacePath;
const refresh = () => useWorkspaceStore.getState().refresh();

/**
 * Runs one bulk git action: toasts git's output (or `success`), refreshes the workspace and reports a failure readably
 * (long git errors in a dialog). Resolves to whether git succeeded.
 */
async function run(
  call: () => Promise<GitCommandOutput | void>,
  success: string,
  errorTitle: string
): Promise<boolean> {
  try {
    const res = await call();
    const output = res && typeof res === 'object' ? res.output : '';
    showToast(output && output.length <= 90 && !output.includes('\n') ? output : success);
    return true;
  } catch (err: unknown) {
    reportGitError(errorTitle, err);
    return false;
  } finally {
    await refresh();
  }
}

/**
 * The Git panel's VS Code style bulk actions and the stash list, per repository (`rootPath`, default: the first root).
 */
export interface GitBulkState {
  /** `git stash list` of each repository, by root path. */
  stashes: Record<string, GitStashEntry[]>;

  stagePaths: (paths: string[], rootPath?: string) => Promise<boolean>;
  unstagePaths: (paths: string[], rootPath?: string) => Promise<boolean>;
  unstageAll: (rootPath?: string) => Promise<boolean>;
  /** Untracked files among `paths` are deleted only with `deleteUntracked` (the user confirmed it). */
  discardPaths: (paths: string[], deleteUntracked: boolean, rootPath?: string) => Promise<boolean>;
  stashPaths: (paths: string[], name: string, rootPath?: string) => Promise<boolean>;
  /** Every change, untracked files included (`git stash push -u`). */
  stashAll: (name: string, rootPath?: string) => Promise<boolean>;
  loadStashes: (rootPath?: string) => Promise<void>;
  applyStash: (stashRef: string, rootPath?: string) => Promise<boolean>;
  popStash: (stashRef: string, rootPath?: string) => Promise<boolean>;
  dropStash: (stashRef: string, rootPath?: string) => Promise<boolean>;
}

export const useGitBulkStore = create<GitBulkState>((set, get) => {
  const withStashReload = async (rootPath: string, ok: Promise<boolean>) => {
    const result = await ok;
    await get().loadStashes(rootPath);
    return result;
  };

  return {
    stashes: {},

    stagePaths: (paths, rootPath = ws()) =>
      run(() => apiClient.gitStagePaths(rootPath, paths), `${paths.length} dosya stage'lendi`, 'Stage hatası'),
    unstagePaths: (paths, rootPath = ws()) =>
      run(() => apiClient.gitUnstagePaths(rootPath, paths), `${paths.length} dosya unstage edildi`, 'Unstage hatası'),
    unstageAll: (rootPath = ws()) =>
      run(() => apiClient.gitUnstageAll(rootPath), 'Tüm değişiklikler unstage edildi', 'Unstage hatası'),
    discardPaths: (paths, deleteUntracked, rootPath = ws()) =>
      run(
        () => apiClient.gitDiscardPaths(rootPath, paths, deleteUntracked),
        `${paths.length} dosyadaki değişiklikler geri alındı`,
        'Geri alma hatası'
      ),
    stashPaths: (paths, name, rootPath = ws()) =>
      withStashReload(
        rootPath,
        run(
          () => apiClient.gitStashPaths(rootPath, paths, name.trim() || undefined),
          `${paths.length} dosya stash'lendi`,
          'Stash hatası'
        )
      ),
    stashAll: (name, rootPath = ws()) =>
      withStashReload(
        rootPath,
        run(() => apiClient.gitStash(rootPath, name.trim() || undefined), "Değişiklikler stash'lendi", 'Stash hatası')
      ),
    loadStashes: async (rootPath = ws()) => {
      try {
        const list = await apiClient.gitStashList(rootPath);
        set((s) => ({ stashes: { ...s.stashes, [rootPath]: Array.isArray(list) ? list : [] } }));
      } catch {
        // No list (backend not reachable, not a repository): show none rather than an error on every refresh.
        set((s) => ({ stashes: { ...s.stashes, [rootPath]: [] } }));
      }
    },
    applyStash: (stashRef, rootPath = ws()) =>
      withStashReload(
        rootPath,
        run(() => apiClient.gitStashApply(rootPath, stashRef), `${stashRef} uygulandı`, 'Stash uygulama hatası')
      ),
    popStash: (stashRef, rootPath = ws()) =>
      withStashReload(
        rootPath,
        run(() => apiClient.gitStashPopRef(rootPath, stashRef), `${stashRef} uygulandı ve silindi`, 'Stash pop hatası')
      ),
    dropStash: (stashRef, rootPath = ws()) =>
      withStashReload(
        rootPath,
        run(() => apiClient.gitStashDrop(rootPath, stashRef), `${stashRef} silindi`, 'Stash silme hatası')
      )
  };
});
