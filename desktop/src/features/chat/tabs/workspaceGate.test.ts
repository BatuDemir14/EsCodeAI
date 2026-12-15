import { beforeEach, describe, expect, it } from 'vitest';
import {
  belongsTo,
  blockingTab,
  claimRoots,
  releaseRoots,
  resetWorkspaceGate,
  turnRoots,
  workspaceKey
} from './workspaceGate';

beforeEach(() => resetWorkspaceGate());

describe('workspace gate', () => {
  it('a turn waits only for another tab using one of its folders (compared without case or trailing slash)', () => {
    claimRoots('a', turnRoots({ workspacePath: 'C:\\Repo\\Api\\', roots: [] }));

    expect(blockingTab('b', turnRoots({ workspacePath: 'c:/repo/api', roots: [] }))).toBe('a');
    expect(blockingTab('a', turnRoots({ workspacePath: 'c:/repo/api', roots: [] }))).toBeNull();
    expect(blockingTab('b', turnRoots({ workspacePath: '/other', roots: [] }))).toBeNull();
    // A multi-root workspace that contains the folder waits too.
    expect(blockingTab('b', turnRoots({ workspacePath: '/x', roots: [{ path: '/x' }, { path: 'C:/Repo/Api' }] }))).toBe(
      'a'
    );

    releaseRoots('a');
    expect(blockingTab('b', turnRoots({ workspacePath: 'c:/repo/api', roots: [] }))).toBeNull();
  });

  it('a tab stays bound to its workspace by record id or folder', () => {
    const folder = workspaceKey({ workspaceId: '', workspacePath: '/p/app' });
    const stored = workspaceKey({ workspaceId: 'w1', workspacePath: '/p/app' });

    expect(belongsTo('', { workspaceId: 'w2', workspacePath: '/q' })).toBe(true);
    expect(belongsTo(folder, { workspaceId: 'w1', workspacePath: '/p/app/' })).toBe(true);
    expect(belongsTo(stored, { workspaceId: 'w1', workspacePath: '/p/second-root' })).toBe(true);
    expect(belongsTo(stored, { workspaceId: 'w2', workspacePath: '/p/app' })).toBe(false);
    expect(belongsTo(folder, { workspaceId: '', workspacePath: '/p/other' })).toBe(false);
  });
});
