import type { AgentSkill, CustomRule, McpServerConfig, ProjectRulesInfo } from '../types/api';
import { requestJson } from './http';

export const customizeApi = {
  getRules: () => requestJson<CustomRule[]>('/customize/rules'),
  saveRule: (rule: Partial<CustomRule>) =>
    requestJson<CustomRule>('/customize/rules', { method: 'POST', body: JSON.stringify(rule) }),
  deleteRule: (id: string) => requestJson<void>(`/customize/rules/${encodeURIComponent(id)}`, { method: 'DELETE' }),

  /** Names and sizes of the project rule files that go into the system prompt (never their content). */
  getProjectRules: (workspacePath: string) =>
    requestJson<ProjectRulesInfo>(`/customize/project-rules?workspacePath=${encodeURIComponent(workspacePath)}`),

  /** The same for every root of a stored workspace. */
  getProjectRulesForWorkspace: (workspaceId: string) =>
    requestJson<ProjectRulesInfo>(`/customize/project-rules?workspaceId=${encodeURIComponent(workspaceId)}`),

  getSkills: (workspacePath?: string) =>
    requestJson<AgentSkill[]>(
      `/customize/skills${workspacePath ? `?workspacePath=${encodeURIComponent(workspacePath)}` : ''}`
    ),
  saveSkill: (skill: Partial<AgentSkill>) =>
    requestJson<AgentSkill>('/customize/skills', { method: 'POST', body: JSON.stringify(skill) }),
  deleteSkill: (id: string) => requestJson<void>(`/customize/skills/${encodeURIComponent(id)}`, { method: 'DELETE' }),

  getMcpServers: () => requestJson<McpServerConfig[]>('/customize/mcp'),
  saveMcpServer: (server: Partial<McpServerConfig>) =>
    requestJson<McpServerConfig>('/customize/mcp', { method: 'POST', body: JSON.stringify(server) }),
  deleteMcpServer: (id: string) => requestJson<void>(`/customize/mcp/${encodeURIComponent(id)}`, { method: 'DELETE' })
};
