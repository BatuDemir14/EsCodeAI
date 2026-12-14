import { create } from 'zustand';
import { apiClient } from '../../services/apiClient';
import { errorMessage } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';
import type { GitRootStatus } from '../../types/api';
import { detectLanguage } from '../editor/language';
import { useEditorStore } from '../editor/store';
import { addressOf } from '../explorer/roots';
import { useWorkspaceStore, workspaceRoots } from '../explorer/store';
import { useSettingsStore } from '../settings/store';

const ws = () => useWorkspaceStore.getState().workspacePath;
const refresh = () => useWorkspaceStore.getState().refresh();

/** Runs a git command that reports `{ output }`, toasts the result and refreshes the workspace. */
async function runGitCommand(
  call: (rootPath: string) => Promise<{ output: string }>,
  successFallback: string,
  errorLabel: string,
  rootPath: string
): Promise<void> {
  try {
    const res = await call(rootPath);
    showToast(res.output || successFallback);
    await refresh();
  } catch (err: unknown) {
    showToast(`${errorLabel} hatası: ${errorMessage(err)}`);
  }
}

/**
 * Git per workspace root. Every action takes the folder of the repository it works on (`rootPath`, default:
 * the first root), so a commit, stage or checkout in one project never touches another.
 */
export interface GitState {
  /** One entry per workspace root, in root order. A root that is not a repository has `isRepo: false`. */
  repos: GitRootStatus[];

  stage: (path: string, rootPath?: string) => Promise<void>;
  stageAll: (rootPath?: string) => Promise<void>;
  unstage: (path: string, rootPath?: string) => Promise<void>;
  discard: (path: string, rootPath?: string) => Promise<void>;
  commit: (message: string, rootPath?: string) => Promise<void>;
  generateCommitMessage: (rootPath?: string) => Promise<string>;
  checkout: (branch: string, createNew: boolean, rootPath?: string) => Promise<void>;
  push: (rootPath?: string) => Promise<void>;
  pull: (rootPath?: string) => Promise<void>;
  fetch: (rootPath?: string) => Promise<void>;
  setRemote: (url: string, rootPath?: string) => Promise<void>;
  stash: (rootPath?: string) => Promise<void>;
  stashPop: (rootPath?: string) => Promise<void>;
  init: (rootPath?: string) => Promise<void>;
  viewDiff: (path: string, staged: boolean, rootPath?: string) => Promise<void>;
}

/** Git state of the root a file address belongs to (single folder: its only repository). */
export function selectRepoOfRoot(repos: GitRootStatus[], rootPath: string | undefined): GitRootStatus | undefined {
  return repos.find((r) => r.rootPath === rootPath) ?? (repos.length === 1 ? repos[0] : undefined);
}

export const useGitStore = create<GitState>(() => ({
  repos: [],

  stage: async (path, rootPath = ws()) => {
    await apiClient.gitStage(rootPath, path);
    await refresh();
  },
  stageAll: async (rootPath = ws()) => {
    await apiClient.gitStageAll(rootPath);
    await refresh();
  },
  unstage: async (path, rootPath = ws()) => {
    await apiClient.gitUnstage(rootPath, path);
    await refresh();
  },
  discard: async (path, rootPath = ws()) => {
    await apiClient.gitDiscard(rootPath, path);
    await refresh();
  },
  commit: (message, rootPath = ws()) =>
    runGitCommand((w) => apiClient.gitCommit(w, message), 'Committed changes', 'Commit', rootPath),
  generateCommitMessage: async (rootPath = ws()) => {
    const { selectedProviderId, selectedModelId } = useSettingsStore.getState();
    const res = await apiClient.gitGenerateCommitMessage(rootPath, selectedProviderId, selectedModelId);
    return res.message;
  },
  checkout: (branch, createNew, rootPath = ws()) =>
    runGitCommand((w) => apiClient.gitCheckout(w, branch, createNew), `Switched to ${branch}`, 'Branch', rootPath),
  push: (rootPath = ws()) => runGitCommand((w) => apiClient.gitPush(w), 'Pushed to remote', 'Push', rootPath),
  pull: (rootPath = ws()) => runGitCommand((w) => apiClient.gitPull(w), 'Pulled from remote', 'Pull', rootPath),
  fetch: (rootPath = ws()) => runGitCommand((w) => apiClient.gitFetch(w), 'Fetched remote', 'Fetch', rootPath),
  setRemote: (url, rootPath = ws()) =>
    runGitCommand((w) => apiClient.gitSetRemote(w, url), 'Remote updated', 'Remote', rootPath),
  stash: (rootPath = ws()) => runGitCommand((w) => apiClient.gitStash(w), 'Changes stashed', 'Stash', rootPath),
  stashPop: (rootPath = ws()) => runGitCommand((w) => apiClient.gitStashPop(w), 'Stash applied', 'Stash Pop', rootPath),
  init: async (rootPath = ws()) => {
    await apiClient.gitInit(rootPath);
    await refresh();
    showToast('Initialized Git repository');
  },
  viewDiff: async (path, staged, rootPath = ws()) => {
    const [{ diff }, currentFile] = await Promise.all([
      apiClient.getGitDiff(rootPath, path, staged),
      apiClient.readFile(rootPath, path).catch(() => ({ content: '' }))
    ]);
    const roots = workspaceRoots();
    const root = roots.find((r) => r.path === rootPath);
    useEditorStore.getState().showDiffView({
      title: `Git Diff: ${root ? addressOf(roots, root, path) : path}`,
      original: diff || '(No diff preview available)',
      modified: currentFile.content,
      language: detectLanguage(path)
    });
  }
}));
