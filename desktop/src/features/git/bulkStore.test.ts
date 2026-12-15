import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../services/apiClient';
import { useToastStore } from '../../shared/stores/toastStore';
import { resetStores } from '../../test/resetStores';
import { useWorkspaceStore } from '../explorer/store';
import { useGitBulkStore } from './bulkStore';
import { useGitErrorStore } from './errorStore';

let refresh: ReturnType<typeof vi.fn>;
const ok = { success: true, output: '' };

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  refresh = vi.fn().mockResolvedValue(undefined);
  useWorkspaceStore.setState({ workspacePath: '/ws/api', refresh });
});

describe('gitBulkStore', () => {
  it('stages, unstages and discards several paths in the given repository, then refreshes', async () => {
    const stage = vi.spyOn(apiClient, 'gitStagePaths').mockResolvedValue(ok);
    const unstage = vi.spyOn(apiClient, 'gitUnstagePaths').mockResolvedValue(ok);
    const discard = vi.spyOn(apiClient, 'gitDiscardPaths').mockResolvedValue(ok);
    const bulk = useGitBulkStore.getState();

    expect(await bulk.stagePaths(['a', 'b'], '/ws/mobil')).toBe(true);
    await bulk.unstagePaths(['a']);
    await bulk.discardPaths(['a', 'new.txt'], true, '/ws/mobil');

    expect(stage).toHaveBeenCalledExactlyOnceWith('/ws/mobil', ['a', 'b']);
    expect(unstage).toHaveBeenCalledExactlyOnceWith('/ws/api', ['a']);
    expect(discard).toHaveBeenCalledExactlyOnceWith('/ws/mobil', ['a', 'new.txt'], true);
    expect(refresh).toHaveBeenCalledTimes(3);
    expect(useToastStore.getState().message).toBe('2 dosyadaki değişiklikler geri alındı');
  });

  it('stash actions reload the stash list of that repository', async () => {
    const entry = { ref: 'stash@{0}', index: 0, message: 'iş', branch: 'main', relativeDate: 'now' };
    vi.spyOn(apiClient, 'gitStashPaths').mockResolvedValue(ok);
    const list = vi.spyOn(apiClient, 'gitStashList').mockResolvedValue([entry]);

    await useGitBulkStore.getState().stashPaths(['a'], '  iş  ', '/ws/mobil');

    expect(apiClient.gitStashPaths).toHaveBeenCalledWith('/ws/mobil', ['a'], 'iş');
    expect(list).toHaveBeenCalledWith('/ws/mobil');
    expect(useGitBulkStore.getState().stashes['/ws/mobil']).toEqual([entry]);
  });

  it('a short git error is a toast, a long or multi-line one opens the error dialog in full', async () => {
    vi.spyOn(apiClient, 'gitStashApply').mockRejectedValueOnce(new Error('No stash entries found.'));
    vi.spyOn(apiClient, 'gitStashList').mockResolvedValue([]);
    const bulk = useGitBulkStore.getState();

    expect(await bulk.applyStash('stash@{0}')).toBe(false);
    expect(useToastStore.getState().message).toBe('Stash uygulama hatası: No stash entries found.');
    expect(useGitErrorStore.getState().error).toBeNull();

    const long =
      'error: Your local changes to the following files would be overwritten by merge:\n\tsrc/a.ts\nAborting';
    vi.spyOn(apiClient, 'gitStashPopRef').mockRejectedValueOnce(new Error(long));
    expect(await bulk.popStash('stash@{1}')).toBe(false);
    expect(useGitErrorStore.getState().error).toEqual({ title: 'Stash pop hatası', detail: long });
  });
});
