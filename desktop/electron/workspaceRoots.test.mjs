import { createRequire } from 'node:module';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';

const { resolveAllowedCwd, collectRoots, fetchWorkspaceRoots } = createRequire(import.meta.url)('./workspaceRoots.cjs');

describe('resolveAllowedCwd', () => {
  let base;
  let root;
  let outside;

  beforeAll(() => {
    // .native: on Windows it also expands 8.3 short names (C:\\Users\\RUNNER~1), as resolveAllowedCwd does.
    base = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), 'escode-roots-')));
    root = path.join(base, 'project');
    outside = path.join(base, 'elsewhere');
    fs.mkdirSync(path.join(root, 'src'), { recursive: true });
    fs.mkdirSync(outside);
    fs.writeFileSync(path.join(root, 'file.txt'), 'x');
  });
  afterAll(() => fs.rmSync(base, { recursive: true, force: true }));

  it('accepts a workspace root and a folder below it', () => {
    expect(resolveAllowedCwd(root, [root])).toBe(root);
    expect(resolveAllowedCwd(path.join(root, 'src'), [outside, root])).toBe(path.join(root, 'src'));
  });

  it('rejects folders outside every root, including siblings that share a name prefix', () => {
    fs.mkdirSync(path.join(base, 'project-secrets'), { recursive: true });
    expect(resolveAllowedCwd(outside, [root])).toBeNull();
    expect(resolveAllowedCwd(base, [root])).toBeNull();
    expect(resolveAllowedCwd(path.join(base, 'project-secrets'), [root])).toBeNull();
    expect(resolveAllowedCwd(path.join(root, '..', 'elsewhere'), [root])).toBeNull();
    expect(resolveAllowedCwd(os.homedir(), [root])).toBeNull();
  });

  it('rejects when no workspace is open', () => {
    expect(resolveAllowedCwd(root, [])).toBeNull();
  });

  it('rejects files, missing folders, relative paths and non-strings', () => {
    expect(resolveAllowedCwd(path.join(root, 'file.txt'), [root])).toBeNull();
    expect(resolveAllowedCwd(path.join(root, 'missing'), [root])).toBeNull();
    expect(resolveAllowedCwd('src', [root])).toBeNull();
    expect(resolveAllowedCwd('', [root])).toBeNull();
    expect(resolveAllowedCwd(`${root}\0/x`, [root])).toBeNull();
    expect(resolveAllowedCwd(undefined, [root])).toBeNull();
    expect(resolveAllowedCwd({ toString: () => root }, [root])).toBeNull();
  });

  it.skipIf(process.platform === 'win32')('rejects a symlink inside the workspace that points outside it', () => {
    fs.symlinkSync(outside, path.join(root, 'escape'));
    expect(resolveAllowedCwd(path.join(root, 'escape'), [root])).toBeNull();
  });

  it('compares case-insensitively on Windows only', () => {
    const io = { realpath: (p) => p, stat: () => ({ isDirectory: () => true }) };
    const mixed = root.toUpperCase();
    expect(resolveAllowedCwd(mixed, [root.toLowerCase()], { platform: 'win32', ...io })).toBe(mixed);
    if (mixed !== root.toLowerCase()) {
      expect(resolveAllowedCwd(mixed, [root.toLowerCase()], { platform: 'linux', ...io })).toBeNull();
    }
  });
});

describe('workspace roots from the backend', () => {
  it('collects the roots of every workspace plus the active folder, without duplicates', () => {
    const workspaces = [{ roots: [{ path: '/a' }, { path: '/b' }] }, { roots: [{ path: '/a' }, { nope: 1 }] }, null];
    expect(collectRoots(workspaces, { activeWorkspacePath: '/c' })).toEqual(['/a', '/b', '/c']);
    expect(collectRoots('garbage', null)).toEqual([]);
  });

  it('allows nothing when the backend cannot be reached', async () => {
    const roots = await fetchWorkspaceRoots(() => Promise.reject(new Error('down')));
    expect(roots).toEqual([]);
  });

  it('reads /api/workspaces and /api/settings', async () => {
    const asked = [];
    const roots = await fetchWorkspaceRoots(async (apiPath) => {
      asked.push(apiPath);
      return apiPath === '/api/workspaces' ? [{ roots: [{ path: '/a' }] }] : { activeWorkspacePath: '/b' };
    });
    expect(asked.sort()).toEqual(['/api/settings', '/api/workspaces']);
    expect(roots).toEqual(['/a', '/b']);
  });
});
