import { beforeEach, describe, expect, it, vi } from 'vitest';
import { diagnosticsApi } from '../../services/diagnosticsApi';
import type { DiagnosticsStreamEvent } from '../../types/diagnostics';
import { abortableSleep, runDiagnosticsStream } from './streamLoop';

beforeEach(() => {
  vi.restoreAllMocks();
});

const evt: DiagnosticsStreamEvent = { type: 'status', workspacePath: '/ws', servers: [] };

describe('runDiagnosticsStream', () => {
  it('retries with growing waits up to 30s and starts over after a connection delivered events', async () => {
    const controller = new AbortController();
    let call = 0;
    vi.spyOn(diagnosticsApi, 'stream').mockImplementation(async (onEvent, _signal, onOpen) => {
      call++;
      if (call === 8) {
        onOpen?.();
        onEvent(evt);
        return;
      }
      throw new Error('down');
    });
    const waits: number[] = [];
    const sleep = vi.fn(async (ms: number) => {
      waits.push(ms);
      if (waits.length === 9) controller.abort();
    });
    const onEvent = vi.fn();
    const onOpen = vi.fn();

    await runDiagnosticsStream(controller.signal, { onEvent, onOpen, sleep });

    expect(waits).toEqual([1000, 2000, 4000, 8000, 16000, 30000, 30000, 1000, 2000]);
    expect(onEvent).toHaveBeenCalledWith(evt);
    expect(onOpen).toHaveBeenCalledWith(false);
  });

  it('tells a reconnect apart from the first connection', async () => {
    const controller = new AbortController();
    vi.spyOn(diagnosticsApi, 'stream').mockImplementation(async (_onEvent, _signal, onOpen) => {
      onOpen?.();
    });
    let n = 0;
    const onOpen = vi.fn();
    await runDiagnosticsStream(controller.signal, {
      onEvent: vi.fn(),
      onOpen,
      sleep: async () => {
        if (++n === 2) controller.abort();
      }
    });
    expect(onOpen.mock.calls).toEqual([[false], [true]]);
  });

  it('stops at once when aborted', async () => {
    const controller = new AbortController();
    const stream = vi.spyOn(diagnosticsApi, 'stream').mockImplementation(async () => {
      controller.abort();
      throw new Error('aborted');
    });
    const sleep = vi.fn(async () => undefined);
    await runDiagnosticsStream(controller.signal, { onEvent: vi.fn(), sleep });
    expect(stream).toHaveBeenCalledTimes(1);
    expect(sleep).not.toHaveBeenCalled();
  });

  it('an abortable sleep ends early on abort', async () => {
    const controller = new AbortController();
    const done = abortableSleep(60_000, controller.signal);
    controller.abort();
    await expect(done).resolves.toBeUndefined();
  });
});
