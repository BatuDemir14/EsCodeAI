import type { McpServerStatus, McpToolPolicy } from '../types/mcp';
import { requestJson } from './http';

const query = (workspaceId?: string) => (workspaceId ? `?workspaceId=${encodeURIComponent(workspaceId)}` : '');
const server = (key: string) => `/mcp/servers/${encodeURIComponent(key)}`;

/** Runtime side of the MCP client: status, restart/stop, stderr log, tool settings, workspace approvals. */
export const mcpApi = {
  getMcpStatus: (workspaceId?: string) => requestJson<McpServerStatus[]>(`/mcp/status${query(workspaceId)}`),
  restartMcpServer: (key: string, workspaceId?: string) =>
    requestJson<void>(`${server(key)}/restart${query(workspaceId)}`, { method: 'POST' }),
  stopMcpServer: (key: string) => requestJson<void>(`${server(key)}/stop`, { method: 'POST' }),
  getMcpLog: (key: string) => requestJson<string[]>(`${server(key)}/log`),
  setMcpToolPolicy: (key: string, toolName: string, policy: McpToolPolicy) =>
    requestJson<void>(`${server(key)}/tools/${encodeURIComponent(toolName)}/policy`, {
      method: 'PUT',
      body: JSON.stringify(policy)
    }),
  approveMcpServer: (key: string, workspaceId: string, fingerprint: string) =>
    requestJson<void>(`${server(key)}/approve${query(workspaceId)}`, {
      method: 'POST',
      body: JSON.stringify({ fingerprint })
    })
};
