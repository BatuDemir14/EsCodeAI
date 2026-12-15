import { diagnosticsApi } from '../../services/diagnosticsApi';
import type { DiagnosticsStreamEvent } from '../../types/diagnostics';

export const STREAM_RETRY_MIN_MS = 1000;
export const STREAM_RETRY_MAX_MS = 30000;

/** Waits `ms`, or less when `signal` aborts first. */
export function abortableSleep(ms: number, signal: AbortSignal): Promise<void> {
  return new Promise((resolve) => {
    if (signal.aborted) return resolve();
    const timer = setTimeout(done, ms);
    function done() {
      clearTimeout(timer);
      signal.removeEventListener('abort', done);
      resolve();
    }
    signal.addEventListener('abort', done);
  });
}

export interface DiagnosticsStreamOptions {
  onEvent: (evt: DiagnosticsStreamEvent) => void;
  /** Runs every time a connection is up; `reconnect` is false for the first one. */
  onOpen?: (reconnect: boolean) => void;
  sleep?: (ms: number, signal: AbortSignal) => Promise<void>;
}

/**
 * Keeps the diagnostics stream open until `signal` aborts. A stream that ends or fails is opened again after
 * 1s, 2s, 4s … at most 30s; the wait starts over once a connection delivered an event.
 */
export async function runDiagnosticsStream(signal: AbortSignal, options: DiagnosticsStreamOptions): Promise<void> {
  const sleep = options.sleep ?? abortableSleep;
  let delay = STREAM_RETRY_MIN_MS;
  let opened = false;
  while (!signal.aborted) {
    let received = false;
    try {
      await diagnosticsApi.stream(
        (evt) => {
          received = true;
          options.onEvent(evt);
        },
        signal,
        () => {
          options.onOpen?.(opened);
          opened = true;
        }
      );
    } catch {
      // Backend down, older backend without the route, or aborted: retried below unless aborted.
    }
    if (signal.aborted) return;
    if (received) delay = STREAM_RETRY_MIN_MS;
    await sleep(delay, signal);
    delay = Math.min(delay * 2, STREAM_RETRY_MAX_MS);
  }
}
