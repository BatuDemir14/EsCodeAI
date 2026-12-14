import { createRequire } from 'node:module';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';

const require = createRequire(import.meta.url);
const { createPtyManager, loadNodePty, resolveShell, sanitizeEnv, isAlive } = require('./ptyManager.cjs');

const loaded = loadNodePty();
const isWindows = process.platform === 'win32';
// The real-shell tests need the native module and a POSIX shell. CI sets ESCODE_REQUIRE_PTY=1 so that a
// node-pty that failed to build shows up as a failure there instead of a silent skip.
const canSpawn = Boolean(loaded.pty) && !isWindows;

async function waitFor(check, what, timeoutMs = 15000) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const value = check();
    if (value) return value;
    if (Date.now() > deadline) throw new Error(`Timed out waiting for ${what}`);
    await new Promise((r) => setTimeout(r, 25));
  }
}

describe('node-pty native module', () => {
  it.skipIf(process.env.ESCODE_REQUIRE_PTY !== '1')('loads on this platform', () => {
    expect(loaded.error).toBeUndefined();
    expect(typeof loaded.pty.spawn).toBe('function');
  });

  it('reports why it is unavailable instead of throwing', () => {
    const failed = loadNodePty(() => {
      throw new Error('no native build');
    });
    expect(failed).toEqual({ error: 'no native build' });
  });
});

describe('sanitizeEnv', () => {
  it('removes the API session token and other EsCode secrets, and keeps the rest', () => {
    const env = sanitizeEnv({
      PATH: '/bin',
      ESCODE_API_TOKEN: 'canary',
      VITE_ESCODE_API_TOKEN: 'canary',
      ESCODE_PROVIDER_KEY: 'canary',
      ESCODE_API_URL: 'http://127.0.0.1:5188',
      ELECTRON_RUN_AS_NODE: '1',
      UNSET: undefined
    });
    expect(env).toEqual({
      PATH: '/bin',
      ESCODE_API_URL: 'http://127.0.0.1:5188',
      TERM: 'xterm-256color',
      COLORTERM: 'truecolor',
      TERM_PROGRAM: 'EsCode'
    });
  });
});

describe('resolveShell', () => {
  it('uses PowerShell on Windows', () => {
    expect(resolveShell({ platform: 'win32', env: { SHELL: '/bin/zsh' } }).file).toBe('powershell.exe');
  });

  it("uses the user's $SHELL as a login shell on macOS", () => {
    const shell = resolveShell({ platform: 'darwin', env: { SHELL: '/opt/fish' }, exists: () => true });
    expect(shell).toEqual({ file: '/opt/fish', args: ['-l'] });
  });

  it('ignores a relative or missing $SHELL and falls back to a system shell', () => {
    const exists = (p) => p === '/bin/bash';
    expect(resolveShell({ platform: 'linux', env: { SHELL: 'evil.sh' }, exists })).toEqual({
      file: '/bin/bash',
      args: []
    });
    expect(resolveShell({ platform: 'linux', env: { SHELL: '/gone/zsh' }, exists }).file).toBe('/bin/bash');
  });
});

describe('flow control and limits (fake pty)', () => {
  function fakePty() {
    const procs = [];
    return {
      procs,
      spawn(file, args, options) {
        const proc = {
          pid: 4_000_000 + procs.length,
          file,
          options,
          written: [],
          paused: 0,
          resumed: 0,
          onData: (cb) => (proc.emitData = cb),
          onExit: (cb) => (proc.emitExit = cb),
          write: (d) => proc.written.push(d),
          resize: () => {},
          pause: () => proc.paused++,
          resume: () => proc.resumed++,
          kill: () => {}
        };
        procs.push(proc);
        return proc;
      }
    };
  }
  const options = { platform: 'win32', env: { ESCODE_API_TOKEN: 'canary', PATH: 'x' } };

  it('pauses a shell that is far ahead of the renderer and resumes it once output is acknowledged', () => {
    const pty = fakePty();
    const manager = createPtyManager({ pty, ...options, highWatermarkChars: 100, lowWatermarkChars: 20 });
    const { id } = manager.create({ cwd: 'C:\\ws', cols: 80, rows: 24 });
    const proc = pty.procs[0];

    proc.emitData('x'.repeat(90));
    expect(proc.paused).toBe(0);
    proc.emitData('x'.repeat(30));
    expect(proc.paused).toBe(1);

    manager.ack(id, 60);
    expect(proc.resumed).toBe(0);
    manager.ack(id, 60);
    expect(proc.resumed).toBe(1);
  });

  it('caps the number of sessions and the size of one input message', () => {
    const pty = fakePty();
    const manager = createPtyManager({ pty, ...options, maxSessions: 2, maxInputChars: 8 });
    const first = manager.create({ cwd: 'C:\\ws' });
    manager.create({ cwd: 'C:\\ws' });
    expect(() => manager.create({ cwd: 'C:\\ws' })).toThrow(/limit/i);

    expect(manager.write(first.id, '12345678')).toBe(true);
    expect(manager.write(first.id, '123456789')).toBe(false);
    expect(manager.write(first.id, { toString: () => 'rm -rf' })).toBe(false);
    expect(manager.write('0'.repeat(32), 'ls')).toBe(false);
    expect(pty.procs[0].written).toEqual(['12345678']);
  });

  it('gives sessions random 128-bit ids and never hands the token to the shell', () => {
    const pty = fakePty();
    const manager = createPtyManager({ pty, ...options });
    const a = manager.create({ cwd: 'C:\\ws' });
    const b = manager.create({ cwd: 'C:\\ws' });
    expect(a.id).toMatch(/^[0-9a-f]{32}$/);
    expect(a.id).not.toBe(b.id);
    expect(pty.procs[0].file).toBe('powershell.exe');
    expect(JSON.stringify(pty.procs[0].options.env)).not.toContain('canary');
  });

  it('requires a working directory and clamps the terminal size', () => {
    const pty = fakePty();
    const manager = createPtyManager({ pty, ...options });
    expect(() => manager.create({ cwd: '' })).toThrow(/working directory/i);
    manager.create({ cwd: 'C:\\ws', cols: 1e9, rows: -5 });
    expect(pty.procs[0].options).toMatchObject({ cols: 500, rows: 1 });
  });
});

// Generous per-test limit: starting shells and a REPL is slow on a loaded CI machine.
describe.skipIf(!canSpawn)('PTY sessions (real shell)', { timeout: 40000 }, () => {
  let manager;
  let dir;
  let output;

  const start = (extraEnv = {}) => {
    const session = manager.create({ cwd: dir, cols: 80, rows: 24 });
    output[session.id] = '';
    return { ...session, ...extraEnv };
  };
  const seen = (id, text) => waitFor(() => output[id].includes(text), `"${text}" in ${JSON.stringify(output[id])}`);

  beforeEach(() => {
    dir = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), 'escode-pty-')));
    fs.mkdirSync(path.join(dir, 'src'));
    output = {};
    manager = createPtyManager({
      pty: loaded.pty,
      // A plain shell without the developer's rc files; the canary must never reach it.
      env: { PATH: process.env.PATH, HOME: dir, SHELL: '/bin/sh', PS1: '$ ', ESCODE_API_TOKEN: 'canary-token' },
      killGraceMs: 150
    });
    manager.onData((id, data) => (output[id] = (output[id] || '') + data));
  });

  afterEach(() => {
    manager.disposeAll();
    fs.rmSync(dir, { recursive: true, force: true });
  });

  it('create -> write `echo` -> read the output -> close', async () => {
    const { id, pid } = start();
    expect(isAlive(pid)).toBe(true);

    manager.write(id, 'echo test-$((40+2))\r');
    await seen(id, 'test-42');

    expect(await manager.kill(id)).toBe(true);
    await waitFor(() => !isAlive(pid), 'the shell to end');
    expect(manager.has(id)).toBe(false);
  });

  it('keeps the working directory between commands', async () => {
    const { id } = start();
    manager.write(id, 'cd src\r');
    manager.write(id, 'echo "now=$(pwd)"\r');
    await seen(id, `now=${path.join(dir, 'src')}`);
  });

  it('resizes the terminal', async () => {
    const { id } = start();
    expect(manager.resize(id, 100, 30)).toBe(true);
    manager.write(id, 'echo "size=$(stty size)"\r');
    await seen(id, 'size=30 100');
    expect(manager.resize('f'.repeat(32), 10, 10)).toBe(false);
  });

  it('Ctrl+C stops the running process and the shell stays usable', async () => {
    const { id, pid } = start();
    manager.write(id, 'sleep 300\r');
    const [child] = await waitFor(() => {
      const others = manager.pidsOf(id).filter((p) => p !== pid);
      return others.length ? others : null;
    }, 'sleep to start');

    manager.write(id, '\x03');
    await waitFor(() => !isAlive(child), 'sleep to stop');
    expect(isAlive(pid)).toBe(true);
    manager.write(id, 'echo alive-$((1+1))\r');
    await seen(id, 'alive-2');
  });

  it('runs an interactive REPL', async () => {
    const { id } = start();
    manager.write(id, `"${process.execPath}"\r`);
    await seen(id, '> ');
    manager.write(id, '6*7+1000\r');
    await seen(id, '1042');
    manager.write(id, '.exit\r');
    // Wait for the REPL to be gone: input written while it is still exiting can be read by it and lost.
    await waitFor(() => manager.pidsOf(id).length === 1, 'the REPL to exit');
    manager.write(id, 'echo back-$((2+3))\r');
    await seen(id, 'back-5');
  });

  it('a long-running process in one session does not block a second session', async () => {
    const busy = start();
    const other = start();
    manager.write(busy.id, 'sleep 300\r');
    await waitFor(() => manager.pidsOf(busy.id).length > 1, 'sleep to start');

    manager.write(other.id, 'echo second-$((20+1))\r');
    await seen(other.id, 'second-21');
    expect(output[busy.id]).not.toContain('second-21');
  });

  it('passes colour escape sequences through and announces a colour terminal', async () => {
    const { id } = start();
    manager.write(id, 'printf \'\\033[31mred\\033[0m\\n\'; echo "term=$TERM"\r');
    await seen(id, '\x1b[31mred\x1b[0m');
    await seen(id, 'term=xterm-256color');
  });

  it('does not expose the API token to the shell', async () => {
    const { id } = start();
    manager.write(id, 'echo "tok=[${ESCODE_API_TOKEN}]"\r');
    await seen(id, 'tok=[]');
    expect(output[id]).not.toContain('canary-token');
  });

  it('closing a session ends its whole process tree (pid check)', async () => {
    const { id } = start();
    manager.write(id, 'sleep 301 &\r');
    manager.write(id, '(sleep 302 &)\r'); // re-parented: its parent exits immediately
    manager.write(id, 'sleep 303\r');
    const pids = await waitFor(() => {
      const all = manager.pidsOf(id);
      return all.length >= 4 ? all : null;
    }, 'the shell and three children');

    await manager.kill(id);

    await waitFor(() => pids.every((p) => !isAlive(p)), `pids ${pids} to end`);
    expect(manager.count()).toBe(0);
  });

  it('disposeAll leaves no child process alive', async () => {
    const sessions = [start(), start(), start()];
    for (const s of sessions) manager.write(s.id, 'sleep 304 & sleep 305\r');
    const pids = await waitFor(() => {
      const all = sessions.flatMap((s) => manager.pidsOf(s.id));
      return all.length >= 9 ? all : null;
    }, 'three shells with two children each');

    manager.disposeAll();

    await waitFor(() => pids.every((p) => !isAlive(p)), `pids ${pids} to end`);
    expect(manager.count()).toBe(0);
    expect(manager.write(sessions[0].id, 'echo nope\r')).toBe(false);
  });

  it('forgets a session whose shell exited and reports the exit', async () => {
    const exits = [];
    manager.onExit((id, info) => exits.push({ id, ...info }));
    const { id, pid } = start();
    manager.write(id, 'exit 7\r');
    await waitFor(() => exits.length === 1, 'the exit event');
    expect(exits[0]).toMatchObject({ id, exitCode: 7 });
    expect(manager.has(id)).toBe(false);
    await waitFor(() => !isAlive(pid), 'the shell to end');
  });
});
