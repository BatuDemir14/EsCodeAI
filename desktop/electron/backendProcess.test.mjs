import { createRequire } from 'node:module';
import { EventEmitter } from 'node:events';
import { spawn as realSpawn } from 'node:child_process';
import { describe, expect, it } from 'vitest';

const { startBackend, stopBackend, killBackendNow, BackendStartError } = createRequire(import.meta.url)(
  './backendProcess.cjs'
);

/** A child process stand-in: records signals and exits when told to (or ignores SIGTERM if stubborn). */
class FakeChild extends EventEmitter {
  constructor({ stubborn = false } = {}) {
    super();
    this.pid = 4321;
    this.exitCode = null;
    this.signalCode = null;
    this.signals = [];
    this.stubborn = stubborn;
  }
  kill(signal = 'SIGTERM') {
    this.signals.push(signal);
    if (this.stubborn && signal === 'SIGTERM') return true;
    queueMicrotask(() => this.exit(null, signal));
    return true;
  }
  exit(code, signal = null) {
    if (this.exitCode !== null || this.signalCode !== null) return;
    this.exitCode = code;
    this.signalCode = signal;
    this.emit('exit', code, signal);
  }
}

const LAUNCH = { command: '/r/backend/EsCode.Api', args: ['--urls', 'http://127.0.0.1:5188'], cwd: '/r/backend' };
const noWait = () => Promise.resolve();

describe('startBackend', () => {
  it('spawns the backend and resolves once health accepts the token', async () => {
    const child = new FakeChild();
    const spawned = [];
    const states = [{ up: false }, { up: false }, { up: true, authorized: true }];

    const result = await startBackend({
      launch: LAUNCH,
      env: { ESCODE_API_TOKEN: 't' },
      spawn: (command, args, options) => {
        spawned.push({ command, args, options });
        return child;
      },
      probe: async () => states.shift(),
      wait: noWait
    });

    expect(result).toBe(child);
    expect(spawned).toHaveLength(1);
    expect(spawned[0].command).toBe(LAUNCH.command);
    expect(spawned[0].options.cwd).toBe('/r/backend');
    expect(spawned[0].options.env.ESCODE_API_TOKEN).toBe('t');
  });

  it('fails with a retryable error when the backend exits during start-up (port taken)', async () => {
    const child = new FakeChild();
    const error = await startBackend({
      launch: LAUNCH,
      env: {},
      spawn: () => child,
      probe: async () => {
        child.exit(1);
        return { up: false };
      },
      wait: noWait
    }).catch((e) => e);

    expect(error).toBeInstanceOf(BackendStartError);
    expect(error.reason).toBe('exited');
    expect(error.retryable).toBe(true);
    expect(error.message).toContain('exit code 1');
  });

  it('fails when spawning throws (missing or non-executable file)', async () => {
    const error = await startBackend({
      launch: LAUNCH,
      env: {},
      spawn: () => {
        throw new Error('EACCES');
      },
      probe: async () => ({ up: false }),
      wait: noWait
    }).catch((e) => e);

    expect(error.reason).toBe('spawn-failed');
    expect(error.retryable).toBe(false);
  });

  it('reports a real ENOENT from child_process as spawn-failed', async () => {
    const error = await startBackend({
      launch: { command: '/nonexistent/escode-backend-for-test', args: [], cwd: process.cwd() },
      env: {},
      spawn: realSpawn,
      probe: async () => ({ up: false }),
      wait: (ms) => new Promise((r) => setTimeout(r, Math.min(ms, 20))),
      timeoutMs: 5000
    }).catch((e) => e);

    expect(error).toBeInstanceOf(BackendStartError);
    expect(['spawn-failed', 'exited']).toContain(error.reason);
  });

  it('stops the child and fails when something else answers on the port without accepting our token', async () => {
    const child = new FakeChild();
    const error = await startBackend({
      launch: LAUNCH,
      env: {},
      spawn: () => child,
      probe: async () => ({ up: true, authorized: false }),
      wait: noWait
    }).catch((e) => e);

    expect(error.reason).toBe('foreign-backend');
    expect(child.signals).toContain('SIGTERM');
  });

  it('stops the child and fails after the timeout', async () => {
    const child = new FakeChild();
    let clock = 0;
    const error = await startBackend({
      launch: LAUNCH,
      env: {},
      spawn: () => child,
      probe: async () => ({ up: false }),
      wait: async () => {
        clock += 1000;
      },
      now: () => clock,
      timeoutMs: 5000
    }).catch((e) => e);

    expect(error.reason).toBe('timeout');
    expect(error.retryable).toBe(false);
    expect(child.exitCode !== null || child.signalCode !== null).toBe(true);
  });
});

describe('stopBackend', () => {
  it('sends SIGTERM on POSIX and resolves when the process exits', async () => {
    const child = new FakeChild();
    await stopBackend(child, { platform: 'darwin', graceMs: 1000 });
    expect(child.signals).toEqual(['SIGTERM']);
    expect(child.signalCode).toBe('SIGTERM');
  });

  it('escalates to SIGKILL when the process ignores SIGTERM', async () => {
    const child = new FakeChild({ stubborn: true });
    await stopBackend(child, { platform: 'linux', graceMs: 20 });
    expect(child.signals).toEqual(['SIGTERM', 'SIGKILL']);
    expect(child.signalCode).toBe('SIGKILL');
  });

  it('kills the whole process tree with taskkill on Windows', async () => {
    const child = new FakeChild();
    const killed = [];
    await stopBackend(child, {
      platform: 'win32',
      graceMs: 1000,
      runTaskkill: async (pid) => {
        killed.push(pid);
        child.exit(1);
      }
    });
    expect(killed).toEqual([4321]);
  });

  it('is a no-op for a process that already exited', async () => {
    const child = new FakeChild();
    child.exit(0);
    await stopBackend(child, { platform: 'linux' });
    expect(child.signals).toEqual([]);
  });

  it('stops a real child process', async () => {
    const child = realSpawn(process.execPath, ['-e', 'setInterval(() => {}, 1000)'], { stdio: 'ignore' });
    await new Promise((r) => child.once('spawn', r));
    await stopBackend(child, { graceMs: 3000 });
    expect(child.exitCode !== null || child.signalCode !== null).toBe(true);
  });
});

describe('killBackendNow', () => {
  it('kills synchronously with SIGKILL on POSIX', () => {
    const child = new FakeChild();
    killBackendNow(child, { platform: 'darwin' });
    expect(child.signals).toEqual(['SIGKILL']);
  });

  it('uses taskkill on Windows', () => {
    const child = new FakeChild();
    const killed = [];
    killBackendNow(child, { platform: 'win32', runTaskkillSync: (pid) => killed.push(pid) });
    expect(killed).toEqual([4321]);
    expect(child.signals).toEqual([]);
  });
});

describe('startWithRetries', () => {
  const { startWithRetries } = createRequire(import.meta.url)('./backendProcess.cjs');

  it('retries on a new port with a NEW token after a retryable failure', async () => {
    const attempts = [];
    let n = 0;
    const result = await startWithRetries({
      pickPort: async (attempt) => (attempt === 0 ? 5188 : 60000 + attempt),
      makeToken: () => `token-${++n}`,
      launchFor: (url) => ({ command: 'x', args: ['--urls', url] }),
      start: async ({ url, token }) => {
        attempts.push({ url, token });
        if (attempts.length < 3) throw new BackendStartError('foreign-backend', 'taken', { retryable: true });
        return 'child';
      }
    });

    expect(attempts.map((a) => a.url)).toEqual([
      'http://127.0.0.1:5188',
      'http://127.0.0.1:60001',
      'http://127.0.0.1:60002'
    ]);
    expect(new Set(attempts.map((a) => a.token)).size).toBe(3);
    expect(result).toEqual({ child: 'child', url: 'http://127.0.0.1:60002', token: 'token-3' });
  });

  it('stops at a failure that another port cannot fix', async () => {
    let calls = 0;
    const error = await startWithRetries({
      pickPort: async () => 5188,
      makeToken: () => 't',
      launchFor: () => ({ command: 'x', args: [] }),
      start: async () => {
        calls++;
        throw new BackendStartError('timeout', 'slow');
      }
    }).catch((e) => e);
    expect(error.reason).toBe('timeout');
    expect(calls).toBe(1);
  });

  it('fails when the bundled backend is missing', async () => {
    const error = await startWithRetries({
      pickPort: async () => 5188,
      makeToken: () => 't',
      launchFor: () => null,
      start: async () => 'never'
    }).catch((e) => e);
    expect(error.reason).toBe('missing');
  });
});
