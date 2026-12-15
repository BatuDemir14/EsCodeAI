import type { GitRootStatus, GitStatusSummary } from '../types/api';
import { requestJson } from './http';

export const gitApi = {
  getGitStatus: (workspacePath: string) =>
    requestJson<GitStatusSummary>(`/git/status?workspacePath=${encodeURIComponent(workspacePath)}`),
  /** Git state of every root of a workspace; a root that is not a repository comes back with `isRepo: false`. */
  getGitStatusAll: (workspaceId: string) =>
    requestJson<GitRootStatus[]>(`/git/status-all?workspaceId=${encodeURIComponent(workspaceId)}`),
  getGitDiff: (workspacePath: string, path?: string, staged = false) =>
    requestJson<{ diff: string }>(
      `/git/diff?workspacePath=${encodeURIComponent(workspacePath)}${path ? `&path=${encodeURIComponent(path)}` : ''}&staged=${staged}`
    ),
  gitStage: (workspacePath: string, path: string) =>
    requestJson('/git/stage', { method: 'POST', body: JSON.stringify({ workspacePath, path }) }),
  gitStageAll: (workspacePath: string) =>
    requestJson('/git/stage-all', { method: 'POST', body: JSON.stringify({ workspacePath }) }),
  gitUnstage: (workspacePath: string, path: string) =>
    requestJson('/git/unstage', { method: 'POST', body: JSON.stringify({ workspacePath, path }) }),
  gitDiscard: (workspacePath: string, path: string) =>
    requestJson('/git/discard', { method: 'POST', body: JSON.stringify({ workspacePath, path }) }),
  gitCommit: (workspacePath: string, message: string) =>
    requestJson<{ success: boolean; output: string }>('/git/commit', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, message })
    }),
  gitGenerateCommitMessage: (workspacePath: string, providerId?: string | null, modelId?: string | null) =>
    requestJson<{ message: string }>('/git/generate-commit-message', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, providerId, modelId })
    }),
  /** The git version of a file (index, or HEAD when `staged`) for the left side of the diff view. */
  getGitBaseFile: (workspacePath: string, path: string, staged: boolean) =>
    requestJson<{ content: string }>(
      `/git/base-file?workspacePath=${encodeURIComponent(workspacePath)}&path=${encodeURIComponent(path)}&staged=${staged}`
    ),
  gitCheckout: (workspacePath: string, branchName: string, createNew: boolean) =>
    requestJson<{ success: boolean; output: string }>('/git/checkout', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, branchName, createNew })
    }),
  gitPush: (workspacePath: string) =>
    requestJson<{ success: boolean; output: string }>('/git/push', {
      method: 'POST',
      body: JSON.stringify({ workspacePath })
    }),
  gitPull: (workspacePath: string) =>
    requestJson<{ success: boolean; output: string }>('/git/pull', {
      method: 'POST',
      body: JSON.stringify({ workspacePath })
    }),
  gitFetch: (workspacePath: string) =>
    requestJson<{ success: boolean; output: string }>('/git/fetch', {
      method: 'POST',
      body: JSON.stringify({ workspacePath })
    }),
  gitGetRemote: (workspacePath: string) =>
    requestJson<{ remoteUrl: string }>(`/git/remote?workspacePath=${encodeURIComponent(workspacePath)}`),
  gitSetRemote: (workspacePath: string, remoteUrl: string) =>
    requestJson<{ success: boolean; output: string }>('/git/remote', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, remoteUrl })
    }),
  gitStash: (workspacePath: string, message?: string) =>
    requestJson<{ success: boolean; output: string }>('/git/stash', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, message })
    }),
  gitStashPop: (workspacePath: string) =>
    requestJson<{ success: boolean; output: string }>('/git/stash-pop', {
      method: 'POST',
      body: JSON.stringify({ workspacePath })
    }),
  gitInit: (workspacePath: string) =>
    requestJson<{ success: boolean; output: string }>('/git/init', {
      method: 'POST',
      body: JSON.stringify({ workspacePath })
    })
};
