import type { InlineCompletionRequest, InlineCompletionResponse } from '../../../types/completion';
import { CompletionCache } from './cache';

export const DEFAULT_DEBOUNCE_MS = 300;

/** The subset of Monaco's CancellationToken the controller needs. */
export interface CancellationLike {
  readonly isCancellationRequested: boolean;
  onCancellationRequested(listener: () => void): { dispose(): void };
}

export interface InlineCompletionControllerDeps {
  fetchCompletion: (request: InlineCompletionRequest, signal: AbortSignal) => Promise<InlineCompletionResponse>;
  debounceMs: () => number;
  onRequestStateChange?: (inFlight: boolean) => void;
}

/**
 * One per app: waits for a typing pause, keeps at most one request in flight (a newer call aborts the older
 * one, which also cancels the model call on the backend), answers repeated contexts from a small cache and
 * drops answers that arrive after the text moved on. Errors are swallowed: completions are never shown as errors.
 */
export class InlineCompletionController {
  private readonly cache = new CompletionCache(20);
  private generation = 0;
  private inFlight: AbortController | null = null;
  private pendingWait: { timer: ReturnType<typeof setTimeout>; resolve: (ok: boolean) => void } | null = null;

  constructor(private readonly deps: InlineCompletionControllerDeps) {}

  /** The suggestion for this context, or null (cancelled, superseded, empty or failed). */
  async complete(request: InlineCompletionRequest, token?: CancellationLike): Promise<string | null> {
    const generation = ++this.generation;
    this.cancelPending();

    const key = CompletionCache.key(request.filePath, request.prefix, request.suffix);
    const cached = this.cache.get(key);
    if (cached !== undefined) return cached;

    if (!(await this.wait(this.deps.debounceMs(), token))) return null;
    if (generation !== this.generation || token?.isCancellationRequested) return null;

    const abort = new AbortController();
    this.inFlight = abort;
    this.deps.onRequestStateChange?.(true);
    const subscription = token?.onCancellationRequested(() => abort.abort());
    try {
      const response = await this.deps.fetchCompletion(request, abort.signal);
      if (generation !== this.generation || abort.signal.aborted) return null;
      if (response.status !== 'ok' || !response.completion) return null;
      this.cache.set(key, response.completion);
      return response.completion;
    } catch {
      // Aborted or failed: the backend logs provider failures; the editor just shows nothing.
      return null;
    } finally {
      subscription?.dispose();
      if (this.inFlight === abort) {
        this.inFlight = null;
        this.deps.onRequestStateChange?.(false);
      }
    }
  }

  /** Escape, switching the feature off, or leaving the editor: forget the pending call and abort the request. */
  dismiss(): void {
    this.generation++;
    this.cancelPending();
  }

  get cacheSize(): number {
    return this.cache.size;
  }

  private cancelPending(): void {
    if (this.pendingWait) {
      clearTimeout(this.pendingWait.timer);
      this.pendingWait.resolve(false);
      this.pendingWait = null;
    }
    if (this.inFlight) {
      this.inFlight.abort();
      this.inFlight = null;
      this.deps.onRequestStateChange?.(false);
    }
  }

  /** Resolves true after `ms`, false as soon as a newer call or the token cancels it. */
  private wait(ms: number, token?: CancellationLike): Promise<boolean> {
    return new Promise((resolve) => {
      const cancelListener: { subscription?: { dispose(): void } } = {};
      const settle = (ok: boolean) => {
        cancelListener.subscription?.dispose();
        resolve(ok);
      };
      const timer = setTimeout(() => {
        this.pendingWait = null;
        settle(true);
      }, ms);
      this.pendingWait = { timer, resolve: settle };
      cancelListener.subscription = token?.onCancellationRequested(() => {
        if (this.pendingWait?.resolve === settle) this.cancelPending();
      });
    });
  }
}
