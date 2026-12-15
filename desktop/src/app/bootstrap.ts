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

/** How long to wait between attempts while the backend is still starting (a first `dotnet run` builds first). */
export const BACKEND_RETRY_MS = 1500;

const sleep = (ms: number) => new Promise<void>((r) => setTimeout(r, ms));
let running: Promise<void> | null = null;

/**
 * Loads settings, providers, modes and the last workspace when the app starts. Waits for the backend: on Windows a
 * first `dotnet run` can take longer than the Electron window, and without this the app stayed without settings
 * (the Settings button did nothing) until it was restarted. One failing list (rules, MCP…) no longer blocks the rest.
 * Calls while a bootstrap is running share it.
 */
export function bootstrapApp(maxAttempts = Number.POSITIVE_INFINITY): Promise<void> {
  running ??= runBootstrap(maxAttempts).finally(() => {
    running = null;
  });
  return running;
}

async function runBootstrap(maxAttempts: number): Promise<void> {
  for (let attempt = 1; ; attempt++) {
    if (await bootstrapOnce()) return;
    if (attempt >= maxAttempts) return;
    await sleep(BACKEND_RETRY_MS);
  }
}

const orEmpty = <T>(result: PromiseSettledResult<T[]>): T[] => (result.status === 'fulfilled' ? result.value : []);

/** One attempt; false when the backend is not reachable yet or the settings could not be read. */
async function bootstrapOnce(): Promise<boolean> {
  const settingsStore = useSettingsStore;
  try {
    await apiClient.checkHealth();
    settingsStore.getState().setBackendConnected(true);

    const st = await apiClient.getSettings();
    const [provsResult, mdsResult, rlsResult, mcpsResult] = await Promise.allSettled([
      apiClient.getProviders(),
      apiClient.getModes(),
      apiClient.getRules(),
      apiClient.getMcpServers()
    ]);
    const provs = orEmpty(provsResult);
    const mds = orEmpty(mdsResult);
    const rls = orEmpty(rlsResult);
    const mcps = orEmpty(mcpsResult);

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
    return true;
  } catch {
    // Settings are what every panel needs: without them, try again (the backend may still be starting).
    if (!settingsStore.getState().settings) {
      settingsStore.getState().setBackendConnected(false);
      return false;
    }
    return true;
  }
}
