import type { HookRunInfo } from './hooks';
import type { PermissionDecisionTrace } from './permissions';

/** Settings of turn traces (issue #59); part of `AppSettings`. */
export interface TraceSettingsFields {
  /** Days a turn trace is kept (1-365, default 30). */
  traceRetentionDays?: number;
  /** Most disk space traces may take, in MB (5-1000, default 50). */
  traceMaxStorageMb?: number;
  /** Off by default: also store the full text of every model request, for debugging. */
  traceStoreFullRequests?: boolean;
}

export type ContextComponentKey =
  | 'system_prompt'
  | 'project_rules'
  | 'code_map'
  | 'system_per_turn'
  | 'tool_definitions'
  | 'summary'
  | 'history'
  | 'workspace_context'
  | 'current_message'
  | 'tool_results'
  | 'turn_messages';

export interface ContextComponent {
  key: ContextComponentKey | string;
  tokens: number;
  cacheable: boolean;
}

export interface ContextBreakdown {
  components: ContextComponent[];
  totalTokens: number;
  estimatedTokens: number;
  reportedTokens?: number | null;
  contextLimitTokens: number;
  hashes: Record<string, string>;
  cacheableTokens: number;
  perTurnTokens: number;
}

export interface RetryTrace {
  attempt: number;
  maxAttempts: number;
  delaySeconds: number;
  errorKind: string;
}

export interface ModelCallTrace {
  index: number;
  kind: 'tool_loop' | 'follow_up' | string;
  providerId: string;
  providerKind: string;
  modelId: string;
  startOffsetMs: number;
  durationMs: number;
  firstByteMs?: number | null;
  promptTokens: number;
  completionTokens: number;
  cacheReadTokens: number;
  cacheWriteTokens: number;
  tokensEstimated: boolean;
  estimatedCostUsd?: number | null;
  retries: RetryTrace[];
  fallbacks: string[];
  outcome: 'text' | 'tool_calls' | 'error' | 'cancelled' | string;
  toolCallsRequested: number;
  errorKind?: string | null;
  errorMessage?: string | null;
  context?: ContextBreakdown | null;
  requestTextStored: boolean;
}

export interface ToolCallTrace {
  callId: string;
  name: string;
  modelCallIndex: number;
  startOffsetMs: number;
  durationMs: number;
  outcome: 'ok' | 'error' | 'denied' | string;
  decision: 'allowed' | 'denied' | string;
  decidedBy?: string | null;
  argumentsPreview: string;
  resultPreview: string;
  hooks: HookRunInfo[];
  /** Decisions of the permission layer about this call (issue #55); absent in older traces. */
  permissions?: PermissionDecisionTrace[];
}

export interface TurnTraceEvent {
  offsetMs: number;
  type: string;
  text?: string | null;
}

export interface TurnTraceRecord {
  schemaVersion: number;
  id: string;
  sessionId: string;
  userMessageId: string;
  assistantMessageId?: string | null;
  startedAtUtc: string;
  durationMs: number;
  modeId: string;
  /** Permission mode the turn ran in (issue #55); absent in older traces. */
  permissionMode?: string | null;
  providerId: string;
  providerKind: string;
  modelId: string;
  outcome: 'completed' | 'cancelled' | 'error' | 'blocked' | 'interrupted' | string;
  stopReason?: string | null;
  errorKind?: string | null;
  errorMessage?: string | null;
  promptTokens: number;
  completionTokens: number;
  cacheReadTokens: number;
  cacheWriteTokens: number;
  estimatedCostUsd?: number | null;
  contextLimitTokens: number;
  modelCalls: ModelCallTrace[];
  toolCalls: ToolCallTrace[];
  events: TurnTraceEvent[];
  requestTextStored: boolean;
}

/** The redacted export of a session in both formats (`GET /chat/sessions/{id}/export`). */
export interface SessionExportFiles {
  fileBaseName: string;
  json: string;
  markdown: string;
}

/** `window.escodeDesktop.exportFiles`: shows the save dialog and writes the file the user picked. */
export interface ExportBridge {
  /** Resolves to the saved path, or null when the user cancelled. */
  save: (request: { fileBaseName: string; json: string; markdown: string }) => Promise<string | null>;
}
