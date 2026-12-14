// Real-shell PTY tests for Windows (PowerShell in a ConPTY): the counterpart of the POSIX block in
// ptyManager.test.mjs. CI runs them on windows-latest with ESCODE_REQUIRE_PTY=1.
import { createRequire } from 'node:module';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';

const require = createRequire(import.meta.url);
const { createPtyManager, loadNodePty, isAlive } = require('./ptyManager.cjs');

const loaded = loadNodePty();
const canSpawn = Boolean(loaded.pty) && process.platform === 'win32';

async function waitFor(check, what, timeoutMs = 30000) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const value = check();
    if (value) return value;
    if (Date.now() > deadline) throw new Error(`Timed out waiting for ${what}`);
    await new Promise((r) => setTimeout(r, 50));
  }
}

// Starting PowerShell and listing processes through CIM is slow on a CI machine.
describe.skipIf(!canSpawn)('PTY sessions (real PowerShell on Windows)', { timeout: 90000 }, () => {
  let manager;
  let dir;
  let output;

  // Wide enough that a long temp path is never wrapped by the console.
  const start = () => {
    const session = manager.create({ cwd: dir, cols: 400, rows: 30 });
    output[session.id] = '';
    return session;
  };
  const seen = (id, text) => waitFor(() => output[id].includes(text), `"${text}" in ${JSON.stringify(output[id])}`);
  const childrenOf = (id, pid, count) =>
    waitFor(() => {
      const others = manager.pidsOf(id).filter((p) => p !== pid);
      return others.length >= count ? others : null;
    }, `${count} child process(es)`);

  beforeEach(() => {
    // Spaces and Turkish characters in the working directory.
    dir = fs.mkdtempSync(path.join(os.tmpdir(), 'escode pty çalışma ğüşİ-'));
    output = {};
    manager = createPtyManager({
      pty: loaded.pty,
      env: { ...process.env, ESCODE_API_TOKEN: 'canary-token' },
      killGraceMs: 150
    });
    manager.onData((id, data) => (output[id] = (output[id] || '') + data));
  });

  afterEach(() => {
    manager.disposeAll();
    // The shell may hold the folder for a moment after it was killed.
    fs.rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 });
  });

  it('create -> write a command -> read the output -> close', async () => {
    const { id, pid, shell } = start();
    expect(shell.toLowerCase()).toBe('powershell.exe');
    expect(isAlive(pid)).toBe(true);

    manager.write(id, 'Write-Output ("test-" + (40+2))\r');
    await seen(id, 'test-42');

    expect(await manager.kill(id)).toBe(true);
    await waitFor(() => !isAlive(pid), 'the shell to end');
    expect(manager.has(id)).toBe(false);
  });

  it('starts in the requested folder (spaces and non-ASCII characters) and prints UTF-8', async () => {
    const { id } = start();
    manager.write(id, 'Write-Output ("cwd=" + (Split-Path -Leaf (Get-Location).Path) + "|")\r');
    await seen(id, `cwd=${path.basename(dir)}|`);
  });

  it('Ctrl+C stops the running program and the shell stays usable', async () => {
    const { id, pid } = start();
    manager.write(id, 'ping -n 300 127.0.0.1\r');
    const [child] = await childrenOf(id, pid, 1);

    const before = output[id].length;
    manager.write(id, '\x03');
    await waitFor(() => !isAlive(child), 'ping to stop');
    expect(isAlive(pid)).toBe(true);
    // Input typed before PowerShell shows its prompt again can be dropped while PSReadLine takes the console back.
    await waitFor(() => /PS [^\r\n]*> /.test(output[id].slice(before)), 'the prompt after Ctrl+C');
    manager.write(id, 'Write-Output ("alive-" + (1+1))\r');
    await seen(id, 'alive-2');
  });

  it('does not expose the API token to the shell', async () => {
    const { id } = start();
    manager.write(id, 'Write-Output ("tok=[" + $env:ESCODE_API_TOKEN + "]")\r');
    await seen(id, 'tok=[]');
    expect(output[id]).not.toContain('canary-token');
  });

  it('closing a session ends its whole process tree', async () => {
    const { id, pid } = start();
    // cmd -> ping: a grandchild of the shell.
    manager.write(id, 'cmd /c "ping -n 301 127.0.0.1"\r');
    const children = await childrenOf(id, pid, 2);
    const pids = [pid, ...children];

    await manager.kill(id);

    await waitFor(() => pids.every((p) => !isAlive(p)), `pids ${pids} to end`);
    expect(manager.count()).toBe(0);
  });

  it('disposeAll leaves no child process alive', async () => {
    const sessions = [start(), start()];
    for (const s of sessions) manager.write(s.id, 'ping -n 302 127.0.0.1\r');
    const pids = [];
    for (const s of sessions) pids.push(s.pid, ...(await childrenOf(s.id, s.pid, 1)));

    manager.disposeAll();

    await waitFor(() => pids.every((p) => !isAlive(p)), `pids ${pids} to end`);
    expect(manager.count()).toBe(0);
    expect(manager.write(sessions[0].id, 'Write-Output nope\r')).toBe(false);
  });

  it('forgets a session whose shell exited and reports the exit code', async () => {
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
