import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useChatStore } from '../features/chat/store';
import { useWorkspaceStore } from '../features/explorer/store';
import { useSettingsStore } from '../features/settings/store';
import { apiClient } from '../services/apiClient';
import { workspacesApi } from '../services/workspacesApi';
import { makeSession, makeSettings, makeWorkspace } from '../test/factories';
import { resetStores } from '../test/resetStores';
import { BACKEND_RETRY_MS, bootstrapApp } from './bootstrap';

function mockStartup(settings: ReturnType<typeof makeSettings>) {
  vi.spyOn(apiClient, 'checkHealth').mockResolvedValue({ status: 'ok', service: 'escode' });
  vi.spyOn(apiClient, 'getSettings').mockResolvedValue(settings);
  vi.spyOn(apiClient, 'getProviders').mockResolvedValue([]);
  vi.spyOn(apiClient, 'getModes').mockResolvedValue([]);
  vi.spyOn(apiClient, 'getRules').mockResolvedValue([]);
  vi.spyOn(apiClient, 'getMcpServers').mockResolvedValue([]);
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('bootstrapApp', () => {
  it('restores the last open workspace with all of its roots', async () => {
    mockStartup(makeSettings({ activeWorkspaceId: 'ws-1', activeWorkspacePath: '/ws/api' }));
    const get = vi.spyOn(workspacesApi, 'get').mockResolvedValue(makeWorkspace(['api', 'mobil']));
    const openWorkspace = vi.fn(async () => {
      useWorkspaceStore.setState({
        workspaceId: 'ws-1',
        workspacePath: '/ws/api',
        roots: makeWorkspace(['api', 'mobil']).roots
      });
    });
    useWorkspaceStore.setState({ openWorkspace });
    const sessions = vi.spyOn(apiClient, 'getChatSessionsForWorkspace').mockResolvedValue([makeSession({ id: 's9' })]);
    vi.spyOn(apiClient, 'getChatSession').mockResolvedValue(makeSession({ id: 's9' }));

    await bootstrapApp();

    expect(get).toHaveBeenCalledExactlyOnceWith('ws-1');
    expect(openWorkspace).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({ id: 'ws-1' }));
    expect(useWorkspaceStore.getState().roots.map((r) => r.path)).toEqual(['/ws/api', '/ws/mobil']);
    expect(sessions).toHaveBeenCalledExactlyOnceWith('ws-1');
    expect(useChatStore.getState().activeSession?.id).toBe('s9');
    expect(useSettingsStore.getState().backendConnected).toBe(true);
  });

  it('falls back to the last folder when the workspace is gone', async () => {
    mockStartup(makeSettings({ activeWorkspaceId: 'deleted', activeWorkspacePath: '/ws/api' }));
    vi.spyOn(workspacesApi, 'get').mockRejectedValue(new Error("Workspace 'deleted' not found."));
    const refresh = vi.fn().mockResolvedValue(undefined);
    useWorkspaceStore.setState({ refresh });
    const byPath = vi.spyOn(apiClient, 'getChatSessions').mockResolvedValue([]);

    await bootstrapApp();

    expect(useWorkspaceStore.getState()).toMatchObject({ workspacePath: '/ws/api', roots: [] });
    expect(refresh).toHaveBeenCalledExactlyOnceWith('/ws/api');
    expect(byPath).toHaveBeenCalledExactlyOnceWith('/ws/api');
  });

  it('opens nothing when no workspace was ever opened', async () => {
    mockStartup(makeSettings({ activeWorkspaceId: null, activeWorkspacePath: '' }));
    const get = vi.spyOn(workspacesApi, 'get');
    const byPath = vi.spyOn(apiClient, 'getChatSessions');

    await bootstrapApp();

    expect(get).not.toHaveBeenCalled();
    expect(byPath).not.toHaveBeenCalled();
    expect(useWorkspaceStore.getState().workspacePath).toBe('');
  });

  it('keeps trying until the backend answers, then loads the settings', async () => {
    vi.useFakeTimers();
    try {
      mockStartup(makeSettings({ activeWorkspaceId: null, activeWorkspacePath: '' }));
      const health = vi
        .spyOn(apiClient, 'checkHealth')
        .mockRejectedValueOnce(new Error('ECONNREFUSED'))
        .mockRejectedValueOnce(new Error('ECONNREFUSED'))
        .mockResolvedValue({ status: 'ok', service: 'escode' });

      const done = bootstrapApp();
      await vi.advanceTimersByTimeAsync(BACKEND_RETRY_MS * 3);
      await done;

      expect(health).toHaveBeenCalledTimes(3);
      expect(useSettingsStore.getState().settings).not.toBeNull();
      expect(useSettingsStore.getState().backendConnected).toBe(true);
    } finally {
      vi.useRealTimers();
    }
  });

  it('a failing list (rules) does not keep the settings from loading', async () => {
    mockStartup(makeSettings({ activeWorkspaceId: null, activeWorkspacePath: '' }));
    vi.spyOn(apiClient, 'getRules').mockRejectedValue(new Error('500'));

    await bootstrapApp(1);

    expect(useSettingsStore.getState().settings).not.toBeNull();
  });
});
