import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../services/apiClient';
import { makeMode, makeProvider, makeSettings } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import { LAST_MODEL_STORAGE_KEY, readLastModelChoice, useSettingsStore } from './store';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('settingsStore', () => {
  it('selectProviderAndModel remembers the choice locally and saves it as the backend default', () => {
    const save = vi.spyOn(apiClient, 'saveSettings').mockResolvedValue(makeSettings());
    useSettingsStore.setState({ settings: makeSettings({ defaultProviderId: 'old', defaultModelId: 'old-m' }) });

    useSettingsStore.getState().selectProviderAndModel('p2', 'm2');

    expect(useSettingsStore.getState()).toMatchObject({ selectedProviderId: 'p2', selectedModelId: 'm2' });
    expect(readLastModelChoice()).toEqual({ providerId: 'p2', modelId: 'm2' });
    expect(save).toHaveBeenCalledWith(expect.objectContaining({ defaultProviderId: 'p2', defaultModelId: 'm2' }));
  });

  it('selectProviderAndModel does not call the backend before settings are loaded', () => {
    const save = vi.spyOn(apiClient, 'saveSettings');

    useSettingsStore.getState().selectProviderAndModel('p2', 'm2');

    expect(save).not.toHaveBeenCalled();
    expect(localStorage.getItem(LAST_MODEL_STORAGE_KEY)).not.toBeNull();
  });

  it('saveSettings stores what the backend returns', async () => {
    const normalised = makeSettings({ theme: 'light', maxToolIterations: 25 });
    vi.spyOn(apiClient, 'saveSettings').mockResolvedValue(normalised);

    await useSettingsStore.getState().saveSettings(makeSettings({ theme: 'light', maxToolIterations: 9999 }));

    expect(useSettingsStore.getState().settings).toEqual(normalised);
  });

  it('saveProvider passes the raw key through and reloads the provider list', async () => {
    const save = vi.spyOn(apiClient, 'saveProvider').mockResolvedValue(undefined as never);
    vi.spyOn(apiClient, 'getProviders').mockResolvedValue([makeProvider({ id: 'new', hasApiKey: true })]);

    await useSettingsStore.getState().saveProvider({ id: 'new' }, 'test-key-not-real');

    expect(save).toHaveBeenCalledWith({ id: 'new' }, 'test-key-not-real');
    expect(useSettingsStore.getState().providers.map((p) => p.id)).toEqual(['new']);
  });

  it('deleteCustomMode deletes and reloads the modes', async () => {
    const del = vi.spyOn(apiClient, 'deleteMode').mockResolvedValue(undefined as never);
    vi.spyOn(apiClient, 'getModes').mockResolvedValue([makeMode('agent', 'Agent')]);
    useSettingsStore.setState({ modes: [makeMode('agent', 'Agent'), makeMode('custom', 'Custom')] });

    await useSettingsStore.getState().deleteCustomMode('custom');

    expect(del).toHaveBeenCalledWith('custom');
    expect(useSettingsStore.getState().modes.map((m) => m.id)).toEqual(['agent']);
  });

  it('replaceProvider swaps a single provider in place', () => {
    useSettingsStore.setState({ providers: [makeProvider({ id: 'a' }), makeProvider({ id: 'b', name: 'old' })] });

    useSettingsStore.getState().replaceProvider(makeProvider({ id: 'b', name: 'new' }));

    expect(useSettingsStore.getState().providers.map((p) => p.name)).toEqual(['Local', 'new']);
  });
});
