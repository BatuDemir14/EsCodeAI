import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../services/apiClient';
import { useToastStore } from '../../shared/stores/toastStore';
import { makeDiff, makeWorkspace } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import { useWorkspaceStore } from '../explorer/store';
import { detectLanguage } from './language';
import { useEditorStore } from './store';

const file = (relativePath: string, content = 'x', savedContent = content) => ({ relativePath, content, savedContent });

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  useWorkspaceStore.setState({ workspacePath: '/ws', refresh: vi.fn().mockResolvedValue(undefined) });
});

describe('editorStore', () => {
  it('openFile reads the file once and activates it', async () => {
    const read = vi.spyOn(apiClient, 'readFile').mockResolvedValue({ content: 'hello' } as never);

    await useEditorStore.getState().openFile('src/a.ts');
    await useEditorStore.getState().openFile('src/a.ts', 12);

    expect(read).toHaveBeenCalledTimes(1);
    const s = useEditorStore.getState();
    expect(s.openFiles).toEqual([file('src/a.ts', 'hello')]);
    expect(s.activeFilePath).toBe('src/a.ts');
    expect(s.jumpToLine).toMatchObject({ path: 'src/a.ts', line: 12 });
  });

  it('openFile shows a toast when the file cannot be read', async () => {
    vi.spyOn(apiClient, 'readFile').mockRejectedValue(new Error('not found'));

    await useEditorStore.getState().openFile('missing.ts');

    expect(useEditorStore.getState().openFiles).toEqual([]);
    expect(useToastStore.getState().message).toBe('not found');
  });

  it('closeTab activates the last remaining tab when the active one is closed', () => {
    useEditorStore.setState({ openFiles: [file('a'), file('b'), file('c')], activeFilePath: 'c' });

    useEditorStore.getState().closeTab('c');
    expect(useEditorStore.getState().activeFilePath).toBe('b');

    useEditorStore.getState().closeTab('a');
    expect(useEditorStore.getState().activeFilePath).toBe('b');

    useEditorStore.getState().closeTab('b');
    expect(useEditorStore.getState()).toMatchObject({ openFiles: [], activeFilePath: null });
  });

  it('changeFileContent marks a file dirty and saveFile writes it and clears the dirty state', async () => {
    const write = vi.spyOn(apiClient, 'writeFile').mockResolvedValue(undefined as never);
    useEditorStore.setState({ openFiles: [file('a.ts', 'old')], activeFilePath: 'a.ts' });

    useEditorStore.getState().changeFileContent('a.ts', 'new');
    expect(useEditorStore.getState().openFiles[0]).toEqual(file('a.ts', 'new', 'old'));

    await useEditorStore.getState().saveFile('a.ts');

    expect(write).toHaveBeenCalledWith('/ws', 'a.ts', 'new');
    expect(useEditorStore.getState().openFiles[0]).toEqual(file('a.ts', 'new', 'new'));
    expect(useToastStore.getState().message).toBe('Saved a.ts');
  });

  it('inspectPendingDiff opens a reviewable diff view only for pending diffs', () => {
    useEditorStore.getState().inspectPendingDiff(makeDiff({ id: 'd1', relativePath: 'src/a.ts', status: 0 }));
    expect(useEditorStore.getState().activeDiffView).toMatchObject({
      title: 'src/a.ts (+1 / -1)',
      language: 'typescript',
      pendingDiffId: 'd1'
    });

    useEditorStore.getState().inspectPendingDiff(makeDiff({ id: 'd2', status: 1 }));
    expect(useEditorStore.getState().activeDiffView?.pendingDiffId).toBeUndefined();
  });

  it('applyCodeBlock replaces the active file content, or asks to open a file first', () => {
    useEditorStore.getState().applyCodeBlock('code');
    expect(useToastStore.getState().message).toBe('Open a file in the editor first to apply snippet');

    useEditorStore.setState({ openFiles: [file('a.ts', 'old')], activeFilePath: 'a.ts' });
    useEditorStore.getState().applyCodeBlock('code');
    expect(useEditorStore.getState().openFiles[0].content).toBe('code');
  });

  it('acceptDiff closes the matching diff view and reports the accepted file', async () => {
    vi.spyOn(apiClient, 'acceptDiff').mockResolvedValue(makeDiff({ id: 'd1', relativePath: 'src/a.ts' }));
    useEditorStore.getState().inspectPendingDiff(makeDiff({ id: 'd1' }));

    await useEditorStore.getState().acceptDiff('d1');

    expect(useEditorStore.getState().activeDiffView).toBeNull();
    expect(useToastStore.getState().message).toBe('Accepted changes in src/a.ts');
  });
});

describe('detectLanguage', () => {
  it('maps file extensions to Monaco language ids', () => {
    expect(detectLanguage('a/b.tsx')).toBe('typescript');
    expect(detectLanguage('x.json')).toBe('json');
    expect(detectLanguage('notes.unknownext')).toBe('plaintext');
  });
});

describe('editorStore with several roots', () => {
  beforeEach(() => {
    const workspace = makeWorkspace(['api', 'mobil']);
    useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api' });
  });

  it('reads and saves a file in the root its address names', async () => {
    const read = vi.spyOn(apiClient, 'readFile').mockResolvedValue({ content: 'mobil readme' } as never);
    const write = vi.spyOn(apiClient, 'writeFile').mockResolvedValue(undefined as never);

    await useEditorStore.getState().openFile('mobil:README.md');
    useEditorStore.getState().changeFileContent('mobil:README.md', 'edited');
    await useEditorStore.getState().saveFile('mobil:README.md');

    expect(read).toHaveBeenCalledExactlyOnceWith('/ws/mobil', 'README.md');
    expect(write).toHaveBeenCalledExactlyOnceWith('/ws/mobil', 'README.md', 'edited');
    expect(useEditorStore.getState().openFiles).toEqual([file('mobil:README.md', 'edited')]);
  });

  it('keeps same-named files of two roots as separate tabs', async () => {
    vi.spyOn(apiClient, 'readFile').mockImplementation(async (root) => ({
      path: 'README.md',
      content: `from ${root}`
    }));

    await useEditorStore.getState().openFile('api:README.md');
    await useEditorStore.getState().openFile('mobil:README.md');

    expect(useEditorStore.getState().openFiles).toEqual([
      file('api:README.md', 'from /ws/api'),
      file('mobil:README.md', 'from /ws/mobil')
    ]);
  });

  it('refuses a path that names no open root instead of reading it from the first one', async () => {
    const read = vi.spyOn(apiClient, 'readFile');

    await useEditorStore.getState().openFile('../secrets.txt');

    expect(read).not.toHaveBeenCalled();
    expect(useEditorStore.getState().openFiles).toEqual([]);
    expect(useToastStore.getState().message).toMatch(/does not name a workspace folder/);
  });

  it('reloads clean tabs from their own roots and bulk-accepts in every root', async () => {
    const read = vi
      .spyOn(apiClient, 'readFile')
      .mockImplementation(async (root) => ({ path: '', content: `disk ${root}` }));
    const acceptAll = vi.spyOn(apiClient, 'acceptAllDiffs').mockResolvedValue({ count: 2 });
    useEditorStore.setState({
      openFiles: [file('api:a.cs'), file('mobil:App.tsx'), file('mobil:dirty.ts', 'new', 'old')]
    });

    await useEditorStore.getState().reloadCleanFilesFromDisk();
    await useEditorStore.getState().acceptAllDiffs();

    expect(read.mock.calls).toEqual([
      ['/ws/api', 'a.cs'],
      ['/ws/mobil', 'App.tsx']
    ]);
    expect(useEditorStore.getState().openFiles.map((f) => f.content)).toEqual([
      'disk /ws/api',
      'disk /ws/mobil',
      'new'
    ]);
    expect(acceptAll.mock.calls.map((c) => c[0])).toEqual(['/ws/api', '/ws/mobil']);
    expect(useToastStore.getState().message).toBe('Accepted 4 file diff(s)');
  });

  it('rejecting a diff closes the tab of that root only', async () => {
    vi.spyOn(apiClient, 'rejectDiff').mockResolvedValue(
      makeDiff({ workspacePath: '/ws/mobil', rootId: 'root-mobil', relativePath: 'README.md' })
    );
    useEditorStore.setState({ openFiles: [file('api:README.md'), file('mobil:README.md')] });

    await useEditorStore.getState().rejectDiff('diff-1');

    expect(useEditorStore.getState().openFiles).toEqual([file('api:README.md')]);
  });
});
