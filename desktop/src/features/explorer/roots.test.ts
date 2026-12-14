import { describe, expect, it } from 'vitest';
import { makeDiff, makeNode, makeRoot } from '../../test/factories';
import type { CodeSearchHit } from '../../types/api';
import { joinRelativePath, parentDirOf, renamedPath, targetFolderForNode } from './paths';
import {
  addressHits,
  addressOf,
  addressTree,
  diffAddress,
  effectiveRoots,
  fileName,
  isRootNode,
  locate,
  tryLocate
} from './roots';

const api = makeRoot('api');
const mobil = makeRoot('mobil');
const two = [api, mobil];

describe('workspace roots', () => {
  it('a single folder is one root and its files are plain relative paths', () => {
    const roots = effectiveRoots([], '/projects/shop/');

    expect(roots).toEqual([{ id: '', name: 'shop', path: '/projects/shop/' }]);
    expect(locate(roots, 'src/a.ts')).toEqual({ root: roots[0], rel: 'src/a.ts' });
    // A colon is part of the file name here, not a root prefix.
    expect(locate(roots, 'notes:today.md').rel).toBe('notes:today.md');
    expect(addressOf(roots, roots[0], 'src/a.ts')).toBe('src/a.ts');
    expect(effectiveRoots([], '')).toEqual([]);
  });

  it('with several roots a file is rootName:relative/path', () => {
    expect(locate(two, 'mobil:src/App.tsx')).toEqual({ root: mobil, rel: 'src/App.tsx' });
    expect(locate(two, 'API:README.md').root).toBe(api);
    expect(locate(two, 'api:').rel).toBe('');
    expect(addressOf(two, mobil, 'src/App.tsx')).toBe('mobil:src/App.tsx');
    expect(fileName(two, 'api:README.md')).toBe('README.md');
    expect(fileName(two, 'api:src/a.cs')).toBe('a.cs');
  });

  it('an address that names no open root is rejected instead of being guessed into a project', () => {
    expect(() => locate(two, 'src/a.ts')).toThrow(/does not name a workspace folder/);
    expect(() => locate(two, 'web:src/a.ts')).toThrow(/api, mobil/);
    expect(() => locate([], 'a.ts')).toThrow(/No workspace folder/);
    expect(tryLocate(two, 'web:src/a.ts')).toBeNull();
    expect(tryLocate(two, null)).toBeNull();
  });

  it('diffAddress finds the root of a diff by id, name or folder', () => {
    const diff = makeDiff({ relativePath: 'src/a.cs', workspacePath: '/elsewhere' });

    expect(diffAddress([api], diff)).toBe('src/a.cs');
    expect(diffAddress(two, { ...diff, rootId: 'root-mobil' })).toBe('mobil:src/a.cs');
    expect(diffAddress(two, { ...diff, rootName: 'api' })).toBe('api:src/a.cs');
    expect(diffAddress(two, { ...diff, workspacePath: '/ws/mobil/' })).toBe('mobil:src/a.cs');
    expect(diffAddress(two, diff)).toBe('src/a.cs');
  });

  it('addressHits and addressTree turn root-relative paths into addresses', () => {
    const hits = [{ rootName: 'mobil', relativePath: 'App.tsx', lineNumber: 3, linePreview: '' }] as CodeSearchHit[];
    expect(addressHits(two, hits)[0].relativePath).toBe('mobil:App.tsx');
    expect(addressHits([api], hits)[0].relativePath).toBe('App.tsx');

    const container = makeNode('', [
      makeNode('', [makeNode('src', [makeNode('src/a.cs')])], { name: 'api', rootId: 'root-api' }),
      makeNode('', [makeNode('App.tsx')], { name: 'mobil', rootId: 'root-mobil' })
    ]);
    const tree = addressTree(container);

    expect(tree.children.map((r) => r.relativePath)).toEqual(['api:', 'mobil:']);
    expect(tree.children[0].children[0].relativePath).toBe('api:src');
    expect(tree.children[0].children[0].children[0].relativePath).toBe('api:src/a.cs');
    expect(tree.children[1].children[0].relativePath).toBe('mobil:App.tsx');
    expect(isRootNode(tree.children[0])).toBe(true);
    expect(isRootNode(tree.children[0].children[0])).toBe(false);
    expect(isRootNode(makeNode(''))).toBe(true);
  });
});

describe('explorer paths with several roots', () => {
  it('creates and renames entries inside the root they belong to', () => {
    expect(joinRelativePath('api:', 'new.ts', true)).toBe('api:new.ts');
    expect(joinRelativePath('api:src', 'new.ts', true)).toBe('api:src/new.ts');
    expect(parentDirOf('api:README.md', true)).toBe('api:');
    expect(parentDirOf('api:src/a.cs', true)).toBe('api:src');
    expect(renamedPath('api:README.md', 'NOTES.md', true)).toBe('api:NOTES.md');
    expect(renamedPath('mobil:src/App.tsx', 'Main.tsx', true)).toBe('mobil:src/Main.tsx');
    expect(targetFolderForNode(makeNode('api:README.md'), true)).toBe('api:');
  });

  it('keeps the single-folder behaviour, also for names that contain a colon', () => {
    expect(joinRelativePath('', 'new.ts')).toBe('new.ts');
    expect(joinRelativePath('notes:', 'new.ts')).toBe('notes:/new.ts');
    expect(parentDirOf('notes:today.md')).toBe('');
    expect(renamedPath('README.md', 'NOTES.md')).toBe('NOTES.md');
  });
});
