/** Inline (ghost text) completion: settings fields and the `/api/completion` contract. */

export interface InlineCompletionSettingsFields {
  /** Off by default: when on, the text around the cursor is sent to the completion model. */
  inlineCompletionEnabled?: boolean;
  /** Completion model; empty / null = the default chat provider and model. */
  inlineCompletionProviderId?: string | null;
  inlineCompletionModelId?: string | null;
  /** Typing pause before a request, in ms (100-2000, default 300). */
  inlineCompletionDebounceMs?: number;
}

export interface InlineCompletionSnippet {
  filePath: string;
  content: string;
}

export interface InlineCompletionRequest {
  filePath: string;
  language?: string | null;
  /** At most the last 150 lines before the cursor. */
  prefix: string;
  /** At most the first 50 lines after the cursor. */
  suffix: string;
  openTabSnippets?: InlineCompletionSnippet[];
}

export type InlineCompletionResultStatus = 'ok' | 'disabled' | 'skipped' | 'backoff' | 'timeout' | 'error';

export interface InlineCompletionResponse {
  completion: string;
  status: InlineCompletionResultStatus;
}

export interface InlineCompletionUsage {
  requests: number;
  failures: number;
  promptTokens: number;
  completionTokens: number;
  /** Sum over calls whose model price is known. */
  estimatedCostUsd: number;
  /** Calls whose model has no price. */
  unpricedCalls: number;
}
