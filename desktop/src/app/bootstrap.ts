import { useAgentsStore } from '../features/agents/store';
import { useChatStore } from '../features/chat/store';
import { normalizePermissionMode } from '../features/chat/permissionModes';
import { useWorkspaceStore } from '../features/explorer/store';
import {
  DEFAULT_MODEL_ID,
  DEFAULT_PROVIDER_ID,
  readLastModelChoice,
  useSettingsStore
} from '../features/settings/store';
import { apiClient } from '../services/apiClient';
import { workspacesApi } from '../services/workspacesApi';

/** Loads settings, providers, modes and the last workspace when the app starts. */
export async function bootstrapApp(): Promise<void> {
  const settingsStore = useSettingsStore;
  try {
    await apiClient.checkHealth();
    settingsStore.getState().setBackendConnected(true);

    const [st, provs, mds, rls, mcps] = await Promise.all([
      apiClient.getSettings(),
      apiClient.getProviders(),
      apiClient.getModes(),
      apiClient.getRules(),
      apiClient.getMcpServers()
    ]);

    const savedLastModel = readLastModelChoice();
    settingsStore.setState({
      settings: st,
      providers: provs,
      modes: mds,
      selectedProviderId: savedLastModel?.providerId || st.defaultProviderId || provs[0]?.id || DEFAULT_PROVIDER_ID,
      selectedModelId: savedLastModel?.modelId || st.defaultModelId || provs[0]?.defaultModel || DEFAULT_MODEL_ID
    });
    useAgentsStore.setState({ rules: rls, mcpServers: mcps });
    useChatStore.setState({
      selectedModeId: st.defaultModeId || 'agent',
      permissionMode: normalizePermissionMode(st.defaultPermissionMode)
    });

    // Auto-discover LM Studio loaded models silently on startup without overwriting user's saved last model
    if (provs.some((p) => p.id === DEFAULT_PROVIDER_ID)) {
      apiClient
        .discoverModels(DEFAULT_PROVIDER_ID)
        .then((updated) => {
          settingsStore.getState().replaceProvider(updated);
          if (!savedLastModel?.modelId && !st.defaultModelId && updated.defaultModel) {
            settingsStore.setState({ selectedModelId: updated.defaultModel });
          }
        })
        .catch(() => undefined);
    }

    // The last open workspace comes back with all of its roots; a plain folder path is the fallback.
    const workspace = useWorkspaceStore.getState();
    const lastWorkspace = st.activeWorkspaceId ? await workspacesApi.get(st.activeWorkspaceId).catch(() => null) : null;
    if (lastWorkspace && lastWorkspace.roots.length > 0) {
      await workspace.openWorkspace(lastWorkspace);
    } else if (st.activeWorkspacePath) {
      workspace.setWorkspacePath(st.activeWorkspacePath);
      await workspace.refresh(st.activeWorkspacePath);
    }
    if (useWorkspaceStore.getState().workspacePath) {
      const sessList = await workspace.listChatSessions();
      useChatStore.setState({ sessions: sessList });
      if (sessList.length > 0) {
        useChatStore.setState({ activeSession: await apiClient.getChatSession(sessList[0].id) });
      }
    }
  } catch {
    settingsStore.getState().setBackendConnected(false);
  }
}
