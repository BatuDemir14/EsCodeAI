import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { InlineCompletionRequest, InlineCompletionResponse } from '../../../types/completion';
import { InlineCompletionController, type CancellationLike } from './controller';

function request(prefix = 'function add(a, b) {\n', suffix = '\n}'): InlineCompletionRequest {
  return { filePath: 'src/add.ts', language: 'typescript', prefix, suffix };
}

/** A Monaco-like cancellation token the test can cancel. */
function token(): CancellationLike & { cancel: () => void } {
  const listeners: Array<() => void> = [];
  let cancelled = false;
  return {
    get isCancellationRequested() {
      return cancelled;
    },
    onCancellationRequested(listener) {
      listeners.push(listener);
      return { dispose: () => listeners.splice(listeners.indexOf(listener), 1) };
    },
    cancel() {
      cancelled = true;
      [...listeners].forEach((l) => l());
    }
  };
}

type Fetch = (req: InlineCompletionRequest, signal: AbortSignal) => Promise<InlineCompletionResponse>;

function setup(fetchCompletion: Fetch = async () => ({ completion: '  return a + b;', status: 'ok' })) {
  const fetchMock = vi.fn(fetchCompletion);
  const states: boolean[] = [];
  const controller = new InlineCompletionController({
    fetchCompletion: fetchMock,
    debounceMs: () => 300,
    onRequestStateChange: (s) => states.push(s)
  });
  return { controller, fetchMock, states };
}

/** A request that never answers on its own and rejects when aborted, like fetch. */
const hangingFetch: Fetch = (_req, signal) =>
  new Promise((_resolve, reject) =>
    signal.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')))
  );

beforeEach(() => {
  vi.useFakeTimers();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('InlineCompletionController', () => {
  it('waits for a 300 ms pause: five quick keystrokes make one request', async () => {
    const { controller, fetchMock } = setup();
    const results: Array<Promise<string | null>> = [];
    let prefix = 'const total = ';
    for (const ch of 'a + b') {
      prefix += ch;
      results.push(controller.complete(request(prefix, ';')));
      await vi.advanceTimersByTimeAsync(50);
    }
    expect(fetchMock).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(300);

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0][0].prefix).toBe('const total = a + b');
    const settled = await Promise.all(results);
    expect(settled.slice(0, 4)).toEqual([null, null, null, null]);
    expect(settled[4]).toBe('  return a + b;');
  });

  it('does not ask before the pause is over', async () => {
    const { controller, fetchMock } = setup();
    void controller.complete(request());
    await vi.advanceTimersByTimeAsync(299);
    expect(fetchMock).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(1);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('a new keystroke aborts the request in flight, and its late answer is never shown', async () => {
    const { controller, fetchMock, states } = setup(hangingFetch);
    const first = controller.complete(request('a'));
    await vi.advanceTimersByTimeAsync(300);
    const firstSignal = fetchMock.mock.calls[0][1];
    expect(states).toEqual([true]);

    fetchMock.mockImplementation(async () => ({ completion: 'second', status: 'ok' }));
    const second = controller.complete(request('ab'));

    expect(firstSignal.aborted).toBe(true);
    expect(await first).toBeNull();
    await vi.advanceTimersByTimeAsync(300);
    expect(await second).toBe('second');
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(states).toEqual([true, false, true, false]);
  });

  it('keeps at most one request in flight', async () => {
    let inFlight = 0;
    let maxInFlight = 0;
    const { controller } = setup((req, signal) => {
      inFlight++;
      maxInFlight = Math.max(maxInFlight, inFlight);
      return new Promise((resolve, reject) => {
        const done = () => inFlight--;
        signal.addEventListener('abort', () => {
          done();
          reject(new DOMException('Aborted', 'AbortError'));
        });
        setTimeout(() => {
          done();
          resolve({ completion: req.prefix, status: 'ok' });
        }, 1000);
      });
    });

    for (let i = 0; i < 6; i++) {
      void controller.complete(request(`x${i}`));
      await vi.advanceTimersByTimeAsync(400);
    }
    await vi.advanceTimersByTimeAsync(2000);

    expect(maxInFlight).toBe(1);
  });

  it('answers the same context from the cache without a request', async () => {
    const { controller, fetchMock } = setup();
    const first = controller.complete(request());
    await vi.advanceTimersByTimeAsync(300);
    expect(await first).toBe('  return a + b;');

    expect(await controller.complete(request())).toBe('  return a + b;');
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(controller.cacheSize).toBe(1);
  });

  it('keeps only the last 20 suggestions', async () => {
    const { controller, fetchMock } = setup(async (req) => ({ completion: `s-${req.prefix}`, status: 'ok' }));
    for (let i = 0; i < 21; i++) {
      const pending = controller.complete(request(`p${i}`));
      await vi.advanceTimersByTimeAsync(300);
      await pending;
    }
    expect(controller.cacheSize).toBe(20);

    void controller.complete(request('p20'));
    expect(fetchMock).toHaveBeenCalledTimes(21);
    const evicted = controller.complete(request('p0'));
    await vi.advanceTimersByTimeAsync(300);
    expect(await evicted).toBe('s-p0');
    expect(fetchMock).toHaveBeenCalledTimes(22);
  });

  it('Escape (dismiss) drops the pending call and aborts the request', async () => {
    const { controller, fetchMock } = setup(hangingFetch);
    const waiting = controller.complete(request('a'));
    controller.dismiss();
    await vi.advanceTimersByTimeAsync(300);
    expect(await waiting).toBeNull();
    expect(fetchMock).not.toHaveBeenCalled();

    const running = controller.complete(request('b'));
    await vi.advanceTimersByTimeAsync(300);
    controller.dismiss();
    expect(fetchMock.mock.calls[0][1].aborted).toBe(true);
    expect(await running).toBeNull();
  });

  it("Monaco's cancellation token cancels the wait and the request", async () => {
    const { controller, fetchMock } = setup(hangingFetch);
    const t1 = token();
    const waiting = controller.complete(request('a'), t1);
    t1.cancel();
    expect(await waiting).toBeNull();
    await vi.advanceTimersByTimeAsync(300);
    expect(fetchMock).not.toHaveBeenCalled();

    const t2 = token();
    const running = controller.complete(request('b'), t2);
    await vi.advanceTimersByTimeAsync(300);
    t2.cancel();
    expect(fetchMock.mock.calls[0][1].aborted).toBe(true);
    expect(await running).toBeNull();
  });

  it('shows nothing (and throws nothing) for failures and empty answers', async () => {
    const { controller, fetchMock } = setup(async () => {
      throw new Error('HTTP 500');
    });
    const failed = controller.complete(request('a'));
    await vi.advanceTimersByTimeAsync(300);
    expect(await failed).toBeNull();

    fetchMock.mockImplementation(async () => ({ completion: '', status: 'timeout' }));
    const empty = controller.complete(request('b'));
    await vi.advanceTimersByTimeAsync(300);
    expect(await empty).toBeNull();
    expect(controller.cacheSize).toBe(0);
  });
});
