import { describe, expect, it, vi } from 'vitest';
import { makeFakePtyBridge } from '../../../test/fakePtyBridge';
import { INPUT_CHUNK_CHARS, attachPtySession } from './session';

function fakeTerm() {
  const listeners: { data?: (d: string) => void; resize?: (s: { cols: number; rows: number }) => void } = {};
  const written: string[] = [];
  return {
    cols: 80,
    rows: 24,
    written,
    write: vi.fn((data: string, callback?: () => void) => {
      written.push(data);
      callback?.();
    }),
    onData: (l: (d: string) => void) => ((listeners.data = l), { dispose: () => (listeners.data = undefined) }),
    onResize: (l: (s: { cols: number; rows: number }) => void) => (
      (listeners.resize = l),
      { dispose: () => (listeners.resize = undefined) }
    ),
    type: (d: string) => listeners.data?.(d),
    resizeTo: (cols: number, rows: number) => listeners.resize?.({ cols, rows })
  };
}

async function attach() {
  const fake = makeFakePtyBridge();
  const term = fakeTerm();
  const onStatus = vi.fn();
  const dispose = attachPtySession({ term, bridge: fake.bridge, cwd: '/ws/api', onStatus });
  await vi.waitFor(() => expect(onStatus).toHaveBeenCalledWith('running'));
  return { ...fake, term, onStatus, dispose };
}

describe('attachPtySession', () => {
  it('starts a shell in the workspace root with the terminal size', async () => {
    const { bridge } = await attach();
    expect(bridge.create).toHaveBeenCalledWith({ cwd: '/ws/api', cols: 80, rows: 24 });
  });

  it('sends keystrokes to its own session and splits a large paste', async () => {
    const { bridge, term } = await attach();
    term.type('ls\r');
    expect(bridge.write).toHaveBeenCalledWith('session-1', 'ls\r');

    bridge.write.mockClear();
    term.type('x'.repeat(INPUT_CHUNK_CHARS * 2 + 5));
    expect(bridge.write.mock.calls.map((c) => (c[1] as string).length)).toEqual([
      INPUT_CHUNK_CHARS,
      INPUT_CHUNK_CHARS,
      5
    ]);
  });

  it('renders output of its own session only, and acknowledges what was rendered', async () => {
    const { bridge, term, emitData } = await attach();
    emitData('session-1', 'hello');
    emitData('some-other-session', 'not mine');
    expect(term.written).toEqual(['hello']);
    expect(bridge.ack).toHaveBeenCalledTimes(1);
    expect(bridge.ack).toHaveBeenCalledWith('session-1', 5);
  });

  it('replays output that arrived before the session id was known', async () => {
    const fake = makeFakePtyBridge();
    let resolve!: (s: { id: string; shell: string; cwd: string }) => void;
    fake.bridge.create.mockReturnValueOnce(new Promise((r) => (resolve = r)));
    const term = fakeTerm();
    attachPtySession({ term, bridge: fake.bridge, cwd: '/ws', onStatus: vi.fn() });

    fake.emitData('early', 'prompt$ ');
    fake.emitData('other', 'x');
    resolve({ id: 'early', shell: 'sh', cwd: '/ws' });
    await vi.waitFor(() => expect(term.written).toEqual(['prompt$ ']));
  });

  it('forwards resizes', async () => {
    const { bridge, term } = await attach();
    term.resizeTo(120, 40);
    expect(bridge.resize).toHaveBeenLastCalledWith('session-1', 120, 40);
  });

  it('reports the exit of the shell and stops sending input', async () => {
    const { bridge, term, emitExit, onStatus } = await attach();
    emitExit('session-1', 2);
    expect(onStatus).toHaveBeenLastCalledWith('exited', { exitCode: 2 });
    expect(term.written.join('')).toContain('çıkış kodu 2');
    term.type('ls\r');
    expect(bridge.write).not.toHaveBeenCalled();
  });

  it('disposing kills the session and removes every listener', async () => {
    const { bridge, term, dispose, emitData, listenerCount } = await attach();
    dispose();
    expect(bridge.kill).toHaveBeenCalledWith('session-1');
    expect(listenerCount()).toBe(0);
    emitData('session-1', 'late');
    term.type('ls\r');
    expect(term.written).toEqual([]);
    expect(bridge.write).not.toHaveBeenCalled();
  });

  it('kills a shell that finished starting after its tab was closed', async () => {
    const fake = makeFakePtyBridge();
    let resolve!: (s: { id: string; shell: string; cwd: string }) => void;
    fake.bridge.create.mockReturnValueOnce(new Promise((r) => (resolve = r)));
    const onStatus = vi.fn();
    const dispose = attachPtySession({ term: fakeTerm(), bridge: fake.bridge, cwd: '/ws', onStatus });

    dispose();
    resolve({ id: 'orphan', shell: 'sh', cwd: '/ws' });
    await vi.waitFor(() => expect(fake.bridge.kill).toHaveBeenCalledWith('orphan'));
    expect(onStatus).not.toHaveBeenCalled();
  });

  it('shows why a shell could not be started (for example a folder outside the workspace)', async () => {
    const fake = makeFakePtyBridge();
    fake.bridge.create.mockRejectedValueOnce(new Error('only inside an open workspace folder'));
    const term = fakeTerm();
    const onStatus = vi.fn();
    attachPtySession({ term, bridge: fake.bridge, cwd: '/etc', onStatus });

    await vi.waitFor(() =>
      expect(onStatus).toHaveBeenCalledWith('failed', { error: 'only inside an open workspace folder' })
    );
    expect(term.written.join('')).toContain('only inside an open workspace folder');
  });
});
