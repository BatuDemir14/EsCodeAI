import { createRequire } from 'node:module';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { describe, expect, it } from 'vitest';

const require = createRequire(import.meta.url);
const { runPtySelfTest } = require('./ptySelfTest.cjs');
const { createPtyManager, loadNodePty } = require('./ptyManager.cjs');

const loaded = loadNodePty();

describe('packaged terminal self-test', () => {
  it('reports a missing node-pty instead of throwing', async () => {
    expect(await runPtySelfTest(null, { cwd: os.tmpdir() })).toEqual({ ok: false, error: 'node-pty is not available' });
  });

  it.skipIf(!loaded.pty)(
    'runs a command, a long-running program and closes the whole tree',
    { timeout: 90000 },
    async () => {
      const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'escode self test ğüş-'));
      const env = process.platform === 'win32' ? process.env : { PATH: process.env.PATH, HOME: dir, SHELL: '/bin/sh' };
      const manager = createPtyManager({ pty: loaded.pty, env, killGraceMs: 150 });
      try {
        const result = await runPtySelfTest(manager, { cwd: dir });
        expect(result).toMatchObject({ ok: true });
        expect(result.pids.length).toBeGreaterThan(1);
        expect(manager.count()).toBe(0);
      } finally {
        manager.disposeAll();
        fs.rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 });
      }
    }
  );
});
