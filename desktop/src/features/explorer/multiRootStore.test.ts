import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../services/apiClient';
import { workspacesApi } from '../../services/workspacesApi';
import { useToastStore } from '../../shared/stores/toastStore';
import { makeDiff, makeNode, makeRepo, makeSession, makeSettings, makeWorkspace } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import { useChatStore } from '../chat/store';
import { useEditorStore } from '../editor/store';
import { useGitStore } from '../git/store';
import { useSettingsStore } from '../settings/store';
import { useWorkspaceStore } from './store';

const file = (relativePath: string, content = 'x') => ({ relativePath, content, savedContent: content });

/** What the backend returns for the tree of a workspace with roots "api" and "mobil". */
const container = () =>
  makeNode('', [
    makeNode('', [makeNode('src', [makeNode('src/a.cs')]), makeNode('README.md')], {
      name: 'api',
      rootId: 'root-api',
      rootPath: '/ws/api'
    }),
    makeNode('', [makeNode('README.md')], { name: 'mobil', rootId: 'root-mobil', rootPath: '/ws/mobil' })
  ]);

function mockMultiRootApi() {
  return {
    tree: vi.spyOn(workspacesApi, 'getTree').mockResolvedValue(container()),
    statusAll: vi
      .spyOn(apiClient, 'getGitStatusAll')
      .mockResolvedValue([makeRepo('api'), makeRepo('mobil', { branch: 'develop' })]),
    diffs: vi
      .spyOn(apiClient, 'getDiffs')
      .mockImplementation(async (path) =>
        path === '/ws/mobil' ? [makeDiff({ id: 'd-mobil', workspacePath: '/ws/mobil', relativePath: 'App.tsx' })] : []
      ),
    audit: vi.spyOn(apiClient, 'getAuditLogs').mockResolvedValue([]),
    skills: vi.spyOn(apiClient, 'getSkills').mockResolvedValue([]),
    jobs: vi.spyOn(apiClient, 'getAgentJobs').mockResolvedValue([]),
    read: vi.spyOn(apiClient, 'readFile').mockResolvedValue({ content: 'x' } as never)
  };
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('workspaceStore with several roots', () => {
  it('openWorkspace loads one tree and one git status per root, and the pending diffs of every root', async () => {
    const api = mockMultiRootApi();

    await useWorkspaceStore.getState().openWorkspace(makeWorkspace(['api', 'mobil']));

    const s = useWorkspaceStore.getState();
    expect(s).toMatchObject({ workspaceId: 'ws-1', workspacePath: '/ws/api' });
    expect(api.tree).toHaveBeenCalledWith('ws-1');
    expect(api.statusAll).toHaveBeenCalledWith('ws-1');
    expect(s.tree?.children.map((r) => r.relativePath)).toEqual(['api:', 'mobil:']);
    expect(s.tree?.children[0].children[0].children[0].relativePath).toBe('api:src/a.cs');
    expect(useGitStore.getState().repos.map((r) => `${r.rootName}@${r.branch}`)).toEqual(['api@main', 'mobil@develop']);
    expect(api.diffs.mock.calls.map((c) => c[0])).toEqual(['/ws/api', '/ws/mobil']);
    expect(useEditorStore.getState().pendingDiffs.map((d) => d.id)).toEqual(['d-mobil']);
  });

  it('file actions go to the folder of the root the address names', async () => {
    mockMultiRootApi();
    const write = vi.spyOn(apiClient, 'writeFile').mockResolvedValue(undefined as never);
    const mkdir = vi.spyOn(apiClient, 'createFolder').mockResolvedValue(undefined as never);
    const rename = vi.spyOn(apiClient, 'renamePath').mockResolvedValue(undefined as never);
    const del = vi.spyOn(apiClient, 'deletePath').mockResolvedValue(undefined as never);
    await useWorkspaceStore.getState().openWorkspace(makeWorkspace(['api', 'mobil']));
    const ws = useWorkspaceStore.getState();

    await ws.createFile('mobil:src/New.tsx');
    await ws.createFolder('api:docs');
    await ws.renamePath('mobil:README.md', 'mobil:NOTES.md');
    await ws.deletePath('api:src/a.cs');

    expect(write).toHaveBeenCalledWith('/ws/mobil', 'src/New.tsx', '');
    expect(mkdir).toHaveBeenCalledWith('/ws/api', 'docs');
    expect(rename).toHaveBeenCalledWith('/ws/mobil', 'README.md', 'NOTES.md');
    expect(del).toHaveBeenCalledWith('/ws/api', 'src/a.cs');
    expect(useEditorStore.getState().activeFilePath).toBe('mobil:src/New.tsx');
  });

  it('never deletes a root folder, moves a file across roots, or acts on an unknown root', async () => {
    mockMultiRootApi();
    const rename = vi.spyOn(apiClient, 'renamePath').mockResolvedValue(undefined as never);
    const del = vi.spyOn(apiClient, 'deletePath').mockResolvedValue(undefined as never);
    await useWorkspaceStore.getState().openWorkspace(makeWorkspace(['api', 'mobil']));
    const ws = useWorkspaceStore.getState();

    await ws.deletePath('api:');
    await ws.renamePath('api:README.md', 'mobil:README.md');
    await expect(ws.deletePath('web:src/a.ts')).rejects.toThrow(/does not name a workspace folder/);
    await expect(ws.deletePath('../mobil/README.md')).rejects.toThrow(/does not name a workspace folder/);

    expect(del).not.toHaveBeenCalled();
    expect(rename).not.toHaveBeenCalled();
  });

  it('searchCode searches the whole workspace and returns addresses', async () => {
    mockMultiRootApi();
    const search = vi
      .spyOn(workspacesApi, 'searchCode')
      .mockResolvedValue([
        { rootId: 'root-mobil', rootName: 'mobil', relativePath: 'App.tsx', lineNumber: 2, linePreview: 'x' }
      ]);
    await useWorkspaceStore.getState().openWorkspace(makeWorkspace(['api', 'mobil']));

    const hits = await useWorkspaceStore.getState().searchCode('Order');

    expect(search).toHaveBeenCalledWith('ws-1', 'Order');
    expect(hits[0]).toMatchObject({ relativePath: 'mobil:App.tsx', rootName: 'mobil' });
  });

  it('addFolder adds a root to the open folder and re-addresses the open tabs', async () => {
    mockMultiRootApi();
    vi.spyOn(apiClient, 'getChatSessionsForWorkspace').mockResolvedValue([makeSession({ id: 'kept' })]);
    const open = vi.spyOn(workspacesApi, 'open').mockResolvedValue(makeWorkspace(['api']));
    const addRoot = vi.spyOn(workspacesApi, 'addRoot').mockResolvedValue(makeWorkspace(['api', 'mobil']));
    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    useEditorStore.setState({ openFiles: [file('src/a.cs')], activeFilePath: 'src/a.cs' });

    await useWorkspaceStore.getState().addFolder('/ws/mobil');

    expect(open).toHaveBeenCalledWith('/ws/api');
    expect(addRoot).toHaveBeenCalledWith('ws-1', '/ws/mobil');
    expect(useWorkspaceStore.getState().roots.map((r) => r.name)).toEqual(['api', 'mobil']);
    expect(useEditorStore.getState()).toMatchObject({
      openFiles: [file('api:src/a.cs')],
      activeFilePath: 'api:src/a.cs'
    });
    expect(useChatStore.getState().sessions.map((s) => s.id)).toEqual(['kept']);
    expect(useToastStore.getState().message).toBe("Klasör workspace'e eklendi: mobil");
  });

  it('addFolder reports a folder the backend refuses and leaves the workspace as it was', async () => {
    vi.spyOn(workspacesApi, 'addRoot').mockRejectedValue(new Error('Workspace root folder does not exist'));
    useWorkspaceStore.setState({ workspacePath: '/ws/api', workspaceId: 'ws-1', roots: makeWorkspace(['api']).roots });

    await useWorkspaceStore.getState().addFolder('/missing');

    expect(useWorkspaceStore.getState().roots.map((r) => r.name)).toEqual(['api']);
    expect(useToastStore.getState().message).toBe('Klasör eklenemedi: Workspace root folder does not exist');
  });

  it('removeRoot closes the tabs of that root and goes back to plain paths with one root left', async () => {
    mockMultiRootApi();
    vi.spyOn(apiClient, 'getTree').mockResolvedValue(makeNode('', [makeNode('README.md')]));
    vi.spyOn(apiClient, 'getGitStatus').mockResolvedValue({
      isGitRepo: true,
      currentBranch: 'main',
      ahead: 0,
      behind: 0,
      changes: [],
      branches: [],
      recentCommits: []
    });
    vi.spyOn(apiClient, 'gitGetRemote').mockResolvedValue({ remoteUrl: '' });
    const removeRoot = vi.spyOn(workspacesApi, 'removeRoot').mockResolvedValue(makeWorkspace(['api']));
    await useWorkspaceStore.getState().openWorkspace(makeWorkspace(['api', 'mobil']));
    useEditorStore.setState({
      openFiles: [file('api:src/a.cs'), file('mobil:App.tsx')],
      activeFilePath: 'mobil:App.tsx'
    });

    await useWorkspaceStore.getState().removeRoot('root-mobil');

    expect(removeRoot).toHaveBeenCalledWith('ws-1', 'root-mobil');
    expect(useWorkspaceStore.getState().roots.map((r) => r.name)).toEqual(['api']);
    expect(useEditorStore.getState()).toMatchObject({ openFiles: [file('src/a.cs')], activeFilePath: 'src/a.cs' });
    expect(apiClient.getTree).toHaveBeenCalledWith('/ws/api');
    expect(useGitStore.getState().repos.map((r) => r.rootName)).toEqual(['api']);
  });

  it('removeRoot refuses to remove the last root', async () => {
    const removeRoot = vi.spyOn(workspacesApi, 'removeRoot');
    useWorkspaceStore.setState({ workspacePath: '/ws/api', workspaceId: 'ws-1', roots: makeWorkspace(['api']).roots });

    await useWorkspaceStore.getState().removeRoot('root-api');

    expect(removeRoot).not.toHaveBeenCalled();
  });

  it('the open workspace is carried in every settings save, so it is restored on the next start', async () => {
    mockMultiRootApi();
    const save = vi.spyOn(apiClient, 'saveSettings').mockImplementation(async (s) => s);
    // Settings as loaded at start-up: no workspace id yet.
    useSettingsStore.setState({ settings: makeSettings({ activeWorkspaceId: null, activeWorkspacePath: '/old' }) });

    await useWorkspaceStore.getState().openWorkspace(makeWorkspace(['api', 'mobil']));
    // A draft made from the stale settings (what the settings dialog holds) and a model change.
    await useSettingsStore.getState().saveSettings(makeSettings({ activeWorkspaceId: null, theme: 'light' }));
    useSettingsStore.getState().selectProviderAndModel('p2', 'm2');

    expect(save).toHaveBeenCalledTimes(2);
    for (const [sent] of save.mock.calls) {
      expect(sent).toMatchObject({ activeWorkspaceId: 'ws-1', activeWorkspacePath: '/ws/api' });
    }
    expect(save.mock.calls[0][0].theme).toBe('light');
  });

  it('chat sessions are listed for the workspace when it has several roots, for the folder otherwise', async () => {
    const byWorkspace = vi.spyOn(apiClient, 'getChatSessionsForWorkspace').mockResolvedValue([]);
    const byPath = vi.spyOn(apiClient, 'getChatSessions').mockResolvedValue([]);

    useWorkspaceStore.setState({ workspacePath: '/ws/api', workspaceId: 'ws-1', roots: makeWorkspace(['api']).roots });
    await useWorkspaceStore.getState().listChatSessions();
    useWorkspaceStore.setState({ roots: makeWorkspace(['api', 'mobil']).roots });
    await useWorkspaceStore.getState().listChatSessions();

    expect(byPath).toHaveBeenCalledExactlyOnceWith('/ws/api');
    expect(byWorkspace).toHaveBeenCalledExactlyOnceWith('ws-1');
  });
});
