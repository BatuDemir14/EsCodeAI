/** Hook events (issue #16). */
export type HookEvent = 'PreToolUse' | 'PostToolUse' | 'UserPromptSubmit' | 'Stop';

/** `user`: hooks.json in the application data directory; `workspace`: .escode/hooks.json of a project. */
export type HookSource = 'user' | 'workspace';

export type HookOutcome = 'ok' | 'blocked' | 'warning' | 'timeout' | 'error';

/** One finished hook run: a `hook` SSE event, and the last run shown in the hook list. */
export interface HookRunInfo {
  event: HookEvent;
  source: HookSource;
  /** The command as configured. */
  name: string;
  hookKey: string;
  toolName?: string | null;
  outcome: HookOutcome;
  exitCode?: number | null;
  durationMs: number;
  /** The hook's own output or why it did not run: untrusted, always rendered as plain text. */
  message?: string | null;
  finishedAtUtc: string;
}

/** One hook definition exactly as configured (shown in full in the approval dialog). */
export interface HookDto {
  key: string;
  event: HookEvent;
  matcher?: string | null;
  command: string;
  args?: string[] | null;
  shell: boolean;
  cwd?: string | null;
  env: Record<string, string>;
  timeoutSeconds: number;
  enabled: boolean;
  lastRun?: HookRunInfo | null;
}

export interface HookFileDto {
  source: HookSource;
  /** Workspace root the file belongs to; null for the user's file. */
  rootPath?: string | null;
  filePath: string;
  /** Approval is bound to this fingerprint of the file content. */
  fingerprint: string;
  approved: boolean;
  hooks: HookDto[];
}

export interface HookProblem {
  source: string;
  file: string;
  message: string;
}

export interface HookList {
  files: HookFileDto[];
  problems: HookProblem[];
}
