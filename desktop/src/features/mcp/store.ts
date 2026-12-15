import { create } from 'zustand';
import { apiClient } from '../../services/apiClient';
import type { McpServerConfig, McpServerStatus, McpToolPolicy } from '../../types/mcp';
import { useWorkspaceStore } from '../explorer/store';

const currentWorkspaceId = () => useWorkspaceStore.getState().workspaceId || undefined;

export interface McpState {
  servers: McpServerConfig[];
  statuses: McpServerStatus[];
  logs: Record<string, string[]>;
  error: string | null;
  busyKey: string | null;

  load: () => Promise<void>;
  save: (server: Partial<McpServerConfig>) => Promise<boolean>;
  remove: (id: string) => Promise<void>;
  restart: (key: string) => Promise<void>;
  stop: (key: string) => Promise<void>;
  loadLog: (key: string) => Promise<void>;
  setToolPolicy: (key: string, tool: string, policy: McpToolPolicy) => Promise<void>;
  approve: (key: string, fingerprint: string) => Promise<void>;
}

/** MCP panel state: user server definitions (masked) and the runtime status of every server. */
export const useMcpStore = create<McpState>((set, get) => {
  const run = async (key: string | null, action: () => Promise<unknown>): Promise<boolean> => {
    set({ busyKey: key, error: null });
    try {
      await action();
      return true;
    } catch (e) {
      set({ error: e instanceof Error ? e.message : String(e) });
      return false;
    } finally {
      set({ busyKey: null });
      await get().load();
    }
  };

  return {
    servers: [],
    statuses: [],
    logs: {},
    error: null,
    busyKey: null,

    load: async () => {
      try {
        const [servers, statuses] = await Promise.all([
          apiClient.getMcpServers(),
          apiClient.getMcpStatus(currentWorkspaceId())
        ]);
        set({ servers, statuses });
      } catch (e) {
        set({ error: e instanceof Error ? e.message : String(e) });
      }
    },
    save: (server) => run(null, () => apiClient.saveMcpServer(server)),
    remove: async (id) => {
      await run(id, () => apiClient.deleteMcpServer(id));
    },
    restart: async (key) => {
      await run(key, () => apiClient.restartMcpServer(key, currentWorkspaceId()));
    },
    stop: async (key) => {
      await run(key, () => apiClient.stopMcpServer(key));
    },
    loadLog: async (key) => {
      try {
        const lines = await apiClient.getMcpLog(key);
        set((s) => ({ logs: { ...s.logs, [key]: lines } }));
      } catch (e) {
        set({ error: e instanceof Error ? e.message : String(e) });
      }
    },
    setToolPolicy: async (key, tool, policy) => {
      await run(key, () => apiClient.setMcpToolPolicy(key, tool, policy));
    },
    approve: async (key, fingerprint) => {
      const workspaceId = currentWorkspaceId();
      if (!workspaceId) return;
      await run(key, () => apiClient.approveMcpServer(key, workspaceId, fingerprint));
    }
  };
});
