import type { InlineCompletionRequest, InlineCompletionResponse, InlineCompletionUsage } from '../types/completion';
import { requestJson } from './http';

export const completionApi = {
  /** Aborting `signal` aborts the HTTP request, which cancels the model call on the backend. */
  requestInlineCompletion: (body: InlineCompletionRequest, signal?: AbortSignal) =>
    requestJson<InlineCompletionResponse>('/completion/inline', {
      method: 'POST',
      body: JSON.stringify(body),
      signal
    }),
  getCompletionUsage: () => requestJson<InlineCompletionUsage>('/completion/usage')
};
