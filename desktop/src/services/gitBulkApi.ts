import type { GitCommandOutput, GitStashEntry } from '../types/gitStash';
import { requestJson } from './http';

const post = (path: string, body: object) =>
  requestJson<GitCommandOutput>(path, { method: 'POST', body: JSON.stringify(body) });

/** The Git panel's bulk actions (several files at once) and stash management by reference. */
export const gitBulkApi = {
  gitStagePaths: (workspacePath: string, paths: string[]) => post('/git/stage-paths', { workspacePath, paths }),
  gitUnstagePaths: (workspacePath: string, paths: string[]) => post('/git/unstage-paths', { workspacePath, paths }),
  gitUnstageAll: (workspacePath: string) => post('/git/unstage-all', { workspacePath }),
  /** Tracked files go back to their staged version; untracked ones are deleted only with `deleteUntracked`. */
  gitDiscardPaths: (workspacePath: string, paths: string[], deleteUntracked: boolean) =>
    post('/git/discard-paths', { workspacePath, paths, deleteUntracked }),
  /** `git stash push -u -m <message> -- <paths>` */
  gitStashPaths: (workspacePath: string, paths: string[], message?: string) =>
    post('/git/stash-paths', { workspacePath, paths, message }),
  gitStashList: (workspacePath: string) =>
    requestJson<GitStashEntry[]>(`/git/stashes?workspacePath=${encodeURIComponent(workspacePath)}`),
  gitStashApply: (workspacePath: string, stashRef: string) => post('/git/stashes/apply', { workspacePath, stashRef }),
  gitStashPopRef: (workspacePath: string, stashRef: string) => post('/git/stashes/pop', { workspacePath, stashRef }),
  gitStashDrop: (workspacePath: string, stashRef: string) => post('/git/stashes/drop', { workspacePath, stashRef })
};
