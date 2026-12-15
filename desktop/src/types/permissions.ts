/** Per-session permission mode (issue #55): how much the agent may do without asking. */
export type PermissionMode = 'ask' | 'accept_edits' | 'auto';

/** Permission settings; part of `AppSettings`. */
export interface PermissionSettingsFields {
  /** Mode new chat sessions start in (default `ask`). */
  defaultPermissionMode?: PermissionMode;
  /** Model that judges actions in Auto mode; empty = no evaluator (Auto then asks instead). */
  permissionEvaluatorProviderId?: string | null;
  permissionEvaluatorModelId?: string | null;
  /** Longest wait for the evaluator, in seconds (1-30, default 10); a timeout asks the user. */
  permissionEvaluatorTimeoutSeconds?: number;
}

/** Permission mode stored with a chat session; part of `ChatSession`. Null = the settings default. */
export interface PermissionSessionFields {
  permissionMode?: PermissionMode | null;
}

/** One decision of the permission layer about a tool call (issue #55), shown in the turn trace. */
export interface PermissionDecisionTrace {
  mode: PermissionMode | string;
  /** `terminal`, `edit`, `mcp` or `web`. */
  action: string;
  subject: string;
  verdict: 'allowed' | 'asked' | 'refused' | string;
  /** `rules`, `evaluator` or `allowlist`. */
  decidedBy: string;
  reason: string;
}
