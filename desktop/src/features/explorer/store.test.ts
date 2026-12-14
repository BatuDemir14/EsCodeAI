import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useLayoutStore } from '../../app/layoutStore';
import { apiClient } from '../../services/apiClient';
import { useToastStore } from '../../shared/stores/toastStore';
import { workspacesApi } from '../../services/workspacesApi';
import { makeDiff, makeSession, makeSkill, makeWorkspace } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import type { GitStatusSummary, WorkspaceNode } from '../../types/api';
import { useAgentsStore } from '../agents/store';
import { useChatStore } from '../chat/store';
import { useEditorStore } from '../editor/store';
import { useGitStore } from '../git/store';
import { listWorkspaceFiles, useWorkspaceStore } from './store';

const node = (relativePath: string, children?: WorkspaceNode[]): WorkspaceNode =>
  ({
    name: relativePath.split('/').pop() ?? '',
    relativePath,
    isDirectory: Boolean(children),
    sizeBytes: 0,
    children: children ?? []
  }) as WorkspaceNode;

const tree = node('', [node('src', [node('src/a.ts'), node('src/b.ts')]), node('README.md')]);
const gitStatus = { isGitRepo: true, currentBranch: 'main', changes: [] } as unknown as GitStatusSummary;

function mockWorkspaceApi() {
  vi.spyOn(apiClient, 'getTree').mockResolvedValue(tree);
  vi.spyOn(apiClient, 'getGitStatus').mockResolvedValue(gitStatus);
  vi.spyOn(apiClient, 'getDiffs').mockResolvedValue([makeDiff()]);
  vi.spyOn(apiClient, 'getAuditLogs').mockResolvedValue([]);
  vi.spyOn(apiClient, 'getSkills').mockResolvedValue([makeSkill()]);
  vi.spyOn(apiClient, 'getAgentJobs').mockResolvedValue([]);
  vi.spyOn(apiClient, 'gitGetRemote').mockResolvedValue({ remoteUrl: 'git@example.com:repo.git' } as never);
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('listWorkspaceFiles', () => {
  it('returns files only, depth first', () => {
    expect(listWorkspaceFiles(tree)).toEqual(['src/a.ts', 'src/b.ts', 'README.md']);
    expect(listWorkspaceFiles(null)).toEqual([]);
  });
});

describe('workspaceStore', () => {
  it('refresh loads the tree and fans the results out to the other stores', async () => {
    mockWorkspaceApi();

    await useWorkspaceStore.getState().refresh('/ws');

    expect(useWorkspaceStore.getState().tree).toEqual(tree);
    expect(useGitStore.getState().repos).toEqual([
      expect.objectContaining({
        rootPath: '/ws',
        rootName: 'ws',
        isRepo: true,
        branch: 'main',
        remoteUrl: 'git@example.com:repo.git'
      })
    ]);
    expect(useEditorStore.getState().pendingDiffs).toHaveLength(1);
    expect(useAgentsStore.getState().skills).toHaveLength(1);
  });

  it('refresh reports a load failure as a toast', async () => {
    mockWorkspaceApi();
    vi.spyOn(apiClient, 'getTree').mockRejectedValue(new Error('disk gone'));

    await useWorkspaceStore.getState().refresh('/ws');

    expect(useToastStore.getState().message).toBe('Workspace load error: disk gone');
  });

  it('switchWorkspace resets the editor, loads sessions and closes the folder browser', async () => {
    mockWorkspaceApi();
    const open = vi.spyOn(workspacesApi, 'open').mockResolvedValue(makeWorkspace(['new'], { id: 'ws-new' }));
    vi.spyOn(apiClient, 'getChatSessions').mockResolvedValue([makeSession({ id: 'n1' })]);
    useEditorStore.setState({
      openFiles: [{ relativePath: 'old.ts', content: 'x', savedContent: 'x' }],
      activeFilePath: 'old.ts'
    });
    useChatStore.setState({ activeSession: makeSession({ id: 'old' }) });
    useLayoutStore.setState({ showFolderBrowser: true });

    await useWorkspaceStore.getState().switchWorkspace('/new');

    expect(open).toHaveBeenCalledWith('/new');
    expect(useWorkspaceStore.getState()).toMatchObject({ workspacePath: '/ws/new', workspaceId: 'ws-new' });
    expect(useWorkspaceStore.getState().roots.map((r) => r.name)).toEqual(['new']);
    expect(useEditorStore.getState()).toMatchObject({ openFiles: [], activeFilePath: null });
    expect(useChatStore.getState().sessions.map((s) => s.id)).toEqual(['n1']);
    expect(useChatStore.getState().activeSession).toBeNull();
    expect(useLayoutStore.getState().showFolderBrowser).toBe(false);
  });

  it('switchWorkspace still opens the folder when the backend cannot map it to a workspace', async () => {
    mockWorkspaceApi();
    vi.spyOn(workspacesApi, 'open').mockRejectedValue(new Error('offline'));
    vi.spyOn(apiClient, 'getChatSessions').mockResolvedValue([]);

    await useWorkspaceStore.getState().switchWorkspace('/new');

    expect(useWorkspaceStore.getState()).toMatchObject({ workspacePath: '/new', workspaceId: '', roots: [] });
    expect(apiClient.getTree).toHaveBeenCalledWith('/new');
  });

  it('deletePath deletes on the backend and closes the open tab of that file', async () => {
    mockWorkspaceApi();
    const del = vi.spyOn(apiClient, 'deletePath').mockResolvedValue(undefined as never);
    useWorkspaceStore.setState({ workspacePath: '/ws' });
    useEditorStore.setState({
      openFiles: [{ relativePath: 'src/a.ts', content: 'x', savedContent: 'x' }],
      activeFilePath: 'src/a.ts'
    });

    await useWorkspaceStore.getState().deletePath('src/a.ts');

    expect(del).toHaveBeenCalledWith('/ws', 'src/a.ts');
    expect(useEditorStore.getState().openFiles).toEqual([]);
  });

  it('searchCode resolves to no hits without a workspace', async () => {
    const search = vi.spyOn(apiClient, 'searchCode');

    await expect(useWorkspaceStore.getState().searchCode('foo')).resolves.toEqual([]);
    expect(search).not.toHaveBeenCalled();
  });
});
