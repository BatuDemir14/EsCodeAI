import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../services/apiClient';
import { useToastStore } from '../../shared/stores/toastStore';
import { makeWorkspace } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import { useEditorStore } from '../editor/store';
import { useWorkspaceStore } from '../explorer/store';
import { useSettingsStore } from '../settings/store';
import { useGitStore } from './store';

let refresh: ReturnType<typeof vi.fn>;

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  refresh = vi.fn().mockResolvedValue(undefined);
  useWorkspaceStore.setState({ workspacePath: '/ws', refresh });
});

describe('gitStore', () => {
  it('stage stages the path and refreshes the workspace', async () => {
    const stage = vi.spyOn(apiClient, 'gitStage').mockResolvedValue(undefined as never);

    await useGitStore.getState().stage('src/a.ts');

    expect(stage).toHaveBeenCalledWith('/ws', 'src/a.ts');
    expect(refresh).toHaveBeenCalledTimes(1);
  });

  it('commit toasts the git output (or a fallback) and refreshes', async () => {
    const commit = vi.spyOn(apiClient, 'gitCommit').mockResolvedValue({ output: '[main abc] msg' } as never);

    await useGitStore.getState().commit('msg');
    expect(commit).toHaveBeenCalledWith('/ws', 'msg');
    expect(useToastStore.getState().message).toBe('[main abc] msg');

    commit.mockResolvedValue({ output: '' } as never);
    await useGitStore.getState().commit('msg');
    expect(useToastStore.getState().message).toBe('Committed changes');
    expect(refresh).toHaveBeenCalledTimes(2);
  });

  it('push failure is reported with the operation name and does not refresh', async () => {
    vi.spyOn(apiClient, 'gitPush').mockRejectedValue(new Error('no remote'));

    await useGitStore.getState().push();

    expect(useToastStore.getState().message).toBe('Push hatası: no remote');
    expect(refresh).not.toHaveBeenCalled();
  });

  it('an action given a root runs in that root, not in the first one', async () => {
    const stage = vi.spyOn(apiClient, 'gitStage').mockResolvedValue(undefined as never);
    const commit = vi.spyOn(apiClient, 'gitCommit').mockResolvedValue({ output: '' } as never);
    const checkout = vi.spyOn(apiClient, 'gitCheckout').mockResolvedValue({ output: '' } as never);

    await useGitStore.getState().stage('App.tsx', '/ws/mobil');
    await useGitStore.getState().commit('mobil: fix', '/ws/mobil');
    await useGitStore.getState().checkout('develop', false, '/ws/mobil');

    expect(stage).toHaveBeenCalledExactlyOnceWith('/ws/mobil', 'App.tsx');
    expect(commit).toHaveBeenCalledExactlyOnceWith('/ws/mobil', 'mobil: fix');
    expect(checkout).toHaveBeenCalledExactlyOnceWith('/ws/mobil', 'develop', false);
  });

  it('viewDiff reads the diff and the file from the given root and titles it with the address', async () => {
    const workspace = makeWorkspace(['api', 'mobil']);
    useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api' });
    const diff = vi.spyOn(apiClient, 'getGitDiff').mockResolvedValue({ diff: '+x' });
    const read = vi.spyOn(apiClient, 'readFile').mockResolvedValue({ path: 'App.tsx', content: 'x' });

    await useGitStore.getState().viewDiff('App.tsx', false, '/ws/mobil');

    expect(diff).toHaveBeenCalledExactlyOnceWith('/ws/mobil', 'App.tsx', false);
    expect(read).toHaveBeenCalledExactlyOnceWith('/ws/mobil', 'App.tsx');
    expect(useEditorStore.getState().activeDiffView?.title).toBe('Git Diff: mobil:App.tsx');
  });

  it('generateCommitMessage uses the selected provider and model', async () => {
    const gen = vi.spyOn(apiClient, 'gitGenerateCommitMessage').mockResolvedValue({ message: 'feat: x' } as never);
    useSettingsStore.setState({ selectedProviderId: 'p1', selectedModelId: 'm1' });

    await expect(useGitStore.getState().generateCommitMessage()).resolves.toBe('feat: x');
    expect(gen).toHaveBeenCalledWith('/ws', 'p1', 'm1');
  });
});
