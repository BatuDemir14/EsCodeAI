import { create } from 'zustand';
import { apiClient } from '../../services/apiClient';
import { errorMessage } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';
import type { GitStatusSummary } from '../../types/api';
import { detectLanguage } from '../editor/language';
import { useEditorStore } from '../editor/store';
import { useWorkspaceStore } from '../explorer/store';
import { useSettingsStore } from '../settings/store';

const ws = () => useWorkspaceStore.getState().workspacePath;
const refresh = () => useWorkspaceStore.getState().refresh();

/** Runs a git command that reports `{ output }`, toasts the result and refreshes the workspace. */
async function runGitCommand(
  call: (workspacePath: string) => Promise<{ output: string }>,
  successFallback: string,
  errorLabel: string
): Promise<void> {
  try {
    const res = await call(ws());
    showToast(res.output || successFallback);
    await refresh();
  } catch (err: unknown) {
    showToast(`${errorLabel} hatası: ${errorMessage(err)}`);
  }
}

export interface GitState {
  gitStatus: GitStatusSummary | null;
  gitRemoteUrl: string;

  stage: (path: string) => Promise<void>;
  stageAll: () => Promise<void>;
  unstage: (path: string) => Promise<void>;
  discard: (path: string) => Promise<void>;
  commit: (message: string) => Promise<void>;
  generateCommitMessage: () => Promise<string>;
  checkout: (branch: string, createNew: boolean) => Promise<void>;
  push: () => Promise<void>;
  pull: () => Promise<void>;
  fetch: () => Promise<void>;
  setRemote: (url: string) => Promise<void>;
  stash: () => Promise<void>;
  stashPop: () => Promise<void>;
  init: () => Promise<void>;
  viewDiff: (path: string, staged: boolean) => Promise<void>;
}

export const useGitStore = create<GitState>(() => ({
  gitStatus: null,
  gitRemoteUrl: '',

  stage: async (path) => {
    await apiClient.gitStage(ws(), path);
    await refresh();
  },
  stageAll: async () => {
    await apiClient.gitStageAll(ws());
    await refresh();
  },
  unstage: async (path) => {
    await apiClient.gitUnstage(ws(), path);
    await refresh();
  },
  discard: async (path) => {
    await apiClient.gitDiscard(ws(), path);
    await refresh();
  },
  commit: (message) => runGitCommand((w) => apiClient.gitCommit(w, message), 'Committed changes', 'Commit'),
  generateCommitMessage: async () => {
    const { selectedProviderId, selectedModelId } = useSettingsStore.getState();
    const res = await apiClient.gitGenerateCommitMessage(ws(), selectedProviderId, selectedModelId);
    return res.message;
  },
  checkout: (branch, createNew) =>
    runGitCommand((w) => apiClient.gitCheckout(w, branch, createNew), `Switched to ${branch}`, 'Branch'),
  push: () => runGitCommand((w) => apiClient.gitPush(w), 'Pushed to remote', 'Push'),
  pull: () => runGitCommand((w) => apiClient.gitPull(w), 'Pulled from remote', 'Pull'),
  fetch: () => runGitCommand((w) => apiClient.gitFetch(w), 'Fetched remote', 'Fetch'),
  setRemote: (url) => runGitCommand((w) => apiClient.gitSetRemote(w, url), 'Remote updated', 'Remote'),
  stash: () => runGitCommand((w) => apiClient.gitStash(w), 'Changes stashed', 'Stash'),
  stashPop: () => runGitCommand((w) => apiClient.gitStashPop(w), 'Stash applied', 'Stash Pop'),
  init: async () => {
    await apiClient.gitInit(ws());
    await refresh();
    showToast('Initialized Git repository');
  },
  viewDiff: async (path, staged) => {
    const workspacePath = ws();
    const [{ diff }, currentFile] = await Promise.all([
      apiClient.getGitDiff(workspacePath, path, staged),
      apiClient.readFile(workspacePath, path).catch(() => ({ content: '' }))
    ]);
    useEditorStore.getState().showDiffView({
      title: `Git Diff: ${path}`,
      original: diff || '(No diff preview available)',
      modified: currentFile.content,
      language: detectLanguage(path)
    });
  }
}));
