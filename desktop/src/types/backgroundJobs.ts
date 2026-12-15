import type { PermissionMode } from './permissions';
import type { AgentJob } from './api';

/** Agent job status codes (AgentTaskStatus on the backend). */
export const JobStatus = {
  Pending: 0,
  Running: 1,
  WaitingForApproval: 2,
  Paused: 3,
  Completed: 4,
  Failed: 5,
  Cancelled: 6,
  Queued: 7,
  Interrupted: 8
} as const;

/** What the user decided about a worktree job (JobReviewState). */
export const JobReview = { Open: 0, Merged: 1, KeptAsBranch: 2, Discarded: 3 } as const;

/** Isolation of a job (JobIsolationMode): 0 = in the user's folder, 1 = in a Git worktree of its own. */
export const JobIsolation = { None: 0, Worktree: 1 } as const;

/** A question a background job waits on; answered with the usual terminal approval endpoint. */
export interface AgentJobApproval {
  approvalId: string;
  kind: 'terminal' | 'mcp' | 'web' | string;
  command: string;
  workingDirectory: string;
  reason: string;
  expiresAtUtc: string;
}

/** An agent job with the fields of a background job (issue #18); chat jobs leave them at their defaults. */
export interface BackgroundJob extends AgentJob {
  isolation?: number;
  workspaceId?: string | null;
  rootId?: string | null;
  rootName?: string | null;
  rootPath?: string | null;
  worktreePath?: string | null;
  branchName?: string | null;
  baseCommit?: string | null;
  resultCommit?: string | null;
  reviewState?: number;
  cleanedUp?: boolean;
  stopReason?: string | null;
  pendingApproval?: AgentJobApproval | null;
}

/** One changed file of a job, relative to the repository top. */
export interface JobFileChange {
  path: string;
  status: 'A' | 'M' | 'D' | 'T' | string;
  addedLines: number;
  removedLines: number;
  isBinary: boolean;
}

export interface JobFileVersions {
  path: string;
  original: string | null;
  modified: string | null;
  tooLarge: boolean;
}

export interface BackgroundJobActionResponse {
  success: boolean;
  message: string;
  job: BackgroundJob | null;
  conflictingFiles: string[];
}

export interface BackgroundRootCheck {
  available: boolean;
  reason: string | null;
  branch: string | null;
}

export interface StartBackgroundJobRequest {
  prompt: string;
  modeId?: string | null;
  providerId?: string | null;
  model?: string | null;
  workspaceId: string;
  rootId?: string | null;
  isolation: 'worktree';
  /** Permission mode the job runs in (issue #55); omitted = the settings default. */
  permissionMode?: PermissionMode;
}
