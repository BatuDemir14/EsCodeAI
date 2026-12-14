import { create } from 'zustand';
import { apiClient } from '../../services/apiClient';
import { readJson, writeJson } from '../../shared/helpers/storage';
import type { AppSettings, ModeProfile, ProviderViewDto } from '../../types/api';
import type { ProviderTestResult } from './types';

export const LAST_MODEL_STORAGE_KEY = 'escode.lastModel.v1';
export const DEFAULT_PROVIDER_ID = 'local-lmstudio';
export const DEFAULT_MODEL_ID = 'google/gemma-4-12b-qat';

export interface LastModelChoice {
  providerId?: string;
  modelId?: string;
}

export function readLastModelChoice(): LastModelChoice | null {
  return readJson<LastModelChoice | null>(LAST_MODEL_STORAGE_KEY, null);
}

export interface SettingsState {
  backendConnected: boolean;
  settings: AppSettings | null;
  providers: ProviderViewDto[];
  modes: ModeProfile[];
  selectedProviderId: string;
  selectedModelId: string;

  setBackendConnected: (connected: boolean) => void;
  /** Replaces one provider in the list (used by silent model discovery). */
  replaceProvider: (provider: ProviderViewDto) => void;
  /** Picks the chat model, remembers it locally and stores it as the backend default. */
  selectProviderAndModel: (providerId: string, modelId: string) => void;
  saveSettings: (next: AppSettings) => Promise<void>;
  /**
   * Records which workspace is open. The backend stores it in the same settings object, so every settings
   * save has to carry the current value or the workspace would not come back on the next start.
   */
  noteActiveWorkspace: (workspaceId: string, workspacePath: string) => void;
  reloadSettings: () => Promise<void>;
  saveProvider: (provider: Record<string, unknown>, rawApiKey?: string | null) => Promise<void>;
  deleteProvider: (id: string) => Promise<void>;
  discoverModels: (id: string) => Promise<ProviderViewDto>;
  testProvider: (id: string, modelId?: string) => Promise<ProviderTestResult>;
  saveCustomMode: (mode: Partial<ModeProfile>) => Promise<void>;
  deleteCustomMode: (id: string) => Promise<void>;
}

export const useSettingsStore = create<SettingsState>((set, get) => ({
  backendConnected: false,
  settings: null,
  providers: [],
  modes: [],
  selectedProviderId: DEFAULT_PROVIDER_ID,
  selectedModelId: DEFAULT_MODEL_ID,

  setBackendConnected: (backendConnected) => set({ backendConnected }),
  replaceProvider: (provider) =>
    set((s) => ({ providers: s.providers.map((x) => (x.id === provider.id ? provider : x)) })),

  selectProviderAndModel: (providerId, modelId) => {
    set({ selectedProviderId: providerId, selectedModelId: modelId });
    writeJson(LAST_MODEL_STORAGE_KEY, { providerId, modelId });
    const { settings } = get();
    if (settings) {
      const updated = { ...settings, defaultProviderId: providerId, defaultModelId: modelId };
      set({ settings: updated });
      apiClient.saveSettings(updated).catch(() => undefined);
    }
  },

  saveSettings: async (next) => {
    // `next` may be a draft made before the workspace changed; the open workspace always wins.
    const current = get().settings;
    const saved = await apiClient.saveSettings(
      current
        ? { ...next, activeWorkspaceId: current.activeWorkspaceId, activeWorkspacePath: current.activeWorkspacePath }
        : next
    );
    set({ settings: saved });
  },
  noteActiveWorkspace: (workspaceId, workspacePath) =>
    set((s) =>
      s.settings
        ? { settings: { ...s.settings, activeWorkspaceId: workspaceId || null, activeWorkspacePath: workspacePath } }
        : s
    ),
  reloadSettings: async () => {
    set({ settings: await apiClient.getSettings() });
  },

  saveProvider: async (provider, rawApiKey) => {
    await apiClient.saveProvider(provider, rawApiKey);
    set({ providers: await apiClient.getProviders() });
  },
  deleteProvider: async (id) => {
    await apiClient.deleteProvider(id);
    set({ providers: await apiClient.getProviders() });
  },
  discoverModels: async (id) => {
    const updated = await apiClient.discoverModels(id);
    set({ providers: await apiClient.getProviders() });
    return updated;
  },
  testProvider: (id, modelId) => apiClient.testProvider(id, modelId),

  saveCustomMode: async (mode) => {
    await apiClient.saveMode(mode);
    set({ modes: await apiClient.getModes() });
  },
  deleteCustomMode: async (id) => {
    await apiClient.deleteMode(id);
    set({ modes: await apiClient.getModes() });
  }
}));
