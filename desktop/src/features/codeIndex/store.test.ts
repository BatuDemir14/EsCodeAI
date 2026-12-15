import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { indexApi } from '../../services/indexApi';
import { useToastStore } from '../../shared/stores/toastStore';
import { makeIndexStatus } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import { describeIndex } from './statusText';
import { INDEX_POLL_MS, useCodeIndexStore } from './store';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('code index store', () => {
  it('loads the status of every root', async () => {
    const status = vi
      .spyOn(indexApi, 'status')
      .mockImplementation(async (p) => makeIndexStatus({ rootPath: p, exists: p === '/ws/api', state: 'ready' }));

    await useCodeIndexStore.getState().load(['/ws/api', '/ws/mobil']);

    expect(status.mock.calls.map((c) => c[0])).toEqual(['/ws/api', '/ws/mobil']);
    expect(useCodeIndexStore.getState().byRoot['/ws/api'].exists).toBe(true);
    expect(useCodeIndexStore.getState().byRoot['/ws/mobil'].exists).toBe(false);
  });

  it('polls while a build is running and stops when it is ready', async () => {
    vi.useFakeTimers();
    vi.spyOn(indexApi, 'build').mockResolvedValue(makeIndexStatus({ state: 'queued' }));
    const status = vi
      .spyOn(indexApi, 'status')
      .mockResolvedValueOnce(makeIndexStatus({ state: 'indexing', progressProcessed: 3, progressTotal: 10 }))
      .mockResolvedValue(makeIndexStatus({ state: 'ready', exists: true, fileCount: 10, symbolCount: 42 }));

    await useCodeIndexStore.getState().build('/ws/api', false);
    expect(useCodeIndexStore.getState().byRoot['/ws/api'].state).toBe('queued');

    await vi.advanceTimersByTimeAsync(INDEX_POLL_MS);
    expect(useCodeIndexStore.getState().byRoot['/ws/api'].state).toBe('indexing');

    await vi.advanceTimersByTimeAsync(INDEX_POLL_MS);
    expect(useCodeIndexStore.getState().byRoot['/ws/api'].state).toBe('ready');

    await vi.advanceTimersByTimeAsync(INDEX_POLL_MS * 5);
    expect(status).toHaveBeenCalledTimes(2);
  });

  it('passes force for a rebuild and reports a failed start', async () => {
    const build = vi.spyOn(indexApi, 'build').mockRejectedValue(new Error('Folder not found'));

    await useCodeIndexStore.getState().build('/ws/api', true);

    expect(build).toHaveBeenCalledWith('/ws/api', true);
    expect(useToastStore.getState().message).toBe('İndeksleme başlatılamadı: Folder not found');
  });

  it('removes an index and stores the empty status', async () => {
    useCodeIndexStore.setState({ byRoot: { '/ws/api': makeIndexStatus({ exists: true, state: 'ready' }) } });
    vi.spyOn(indexApi, 'remove').mockResolvedValue(makeIndexStatus());

    await useCodeIndexStore.getState().remove('/ws/api');

    expect(useCodeIndexStore.getState().byRoot['/ws/api'].exists).toBe(false);
    expect(useToastStore.getState().message).toBe('Kod indeksi silindi.');
  });
});

describe('describeIndex', () => {
  it('describes every state', () => {
    expect(describeIndex(undefined)).toBe('İndeks durumu yükleniyor…');
    expect(describeIndex(makeIndexStatus())).toBe('Bu proje henüz indekslenmedi.');
    expect(describeIndex(makeIndexStatus({ state: 'queued' }))).toBe('İndeksleme sırada…');
    expect(describeIndex(makeIndexStatus({ state: 'indexing', progressProcessed: 120, progressTotal: 1604 }))).toBe(
      'İndeksleniyor… 120 / 1.604 dosya'
    );
    expect(describeIndex(makeIndexStatus({ state: 'failed', error: 'disk full' }))).toBe(
      'İndeksleme başarısız: disk full'
    );
    expect(describeIndex(makeIndexStatus({ state: 'ready', exists: true, fileCount: 604, symbolCount: 3258 }))).toBe(
      '604 dosya · 3.258 sembol'
    );
  });
});
