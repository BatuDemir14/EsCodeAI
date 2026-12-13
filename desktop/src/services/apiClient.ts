import type {
  AgentJob,
  AgentSkill,
  AgentStreamEvent,
  AppSettings,
  AuditLogEntry,
  ChatSession,
  CodeSearchHit,
  CustomRule,
  GitStatusSummary,
  McpServerConfig,
  ModeProfile,
  PendingDiffChange,
  ProviderViewDto,
  TerminalCommandResult,
  WorkspaceNode
} from '../types/api';

const BASE_URL = 'http://127.0.0.1:5188/api';

async function requestJson<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`${BASE_URL}${path}`, {
    ...init,
    headers: {
      'Content-Type': 'application/json',
      ...(init?.headers ?? {})
    }
  });

  if (!res.ok) {
    let errText = `HTTP ${res.status}`;
    try {
      const errObj = await res.json();
      errText = errObj.error || JSON.stringify(errObj);
    } catch {
      errText = await res.text();
    }
    throw new Error(errText);
  }

  if (res.status === 204) {
    return undefined as T;
  }
  return res.json() as Promise<T>;
}

export const apiClient = {
  checkHealth: () => requestJson<{ status: string; service: string }>('/health'),

  getSettings: () => requestJson<AppSettings>('/settings'),
  saveSettings: (settings: AppSettings) =>
    requestJson<AppSettings>('/settings', { method: 'PUT', body: JSON.stringify(settings) }),
  getAuditLogs: (limit = 80) => requestJson<AuditLogEntry[]>(`/settings/audit?limit=${limit}`),

  // Model Studio
  getProviders: () => requestJson<ProviderViewDto[]>('/models/providers'),
  saveProvider: (provider: Record<string, unknown>, rawApiKey?: string | null) =>
    requestJson<ProviderViewDto>('/models/providers', {
      method: 'POST',
      body: JSON.stringify({ provider, rawApiKey })
    }),
  deleteProvider: (id: string) => requestJson<void>(`/models/providers/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  discoverModels: (id: string) =>
    requestJson<ProviderViewDto>(`/models/providers/${encodeURIComponent(id)}/discover`, { method: 'POST' }),
  testProvider: (id: string, modelId?: string) =>
    requestJson<{ success: boolean; message: string; latencyMs: number }>(
      `/models/providers/${encodeURIComponent(id)}/test${modelId ? `?modelId=${encodeURIComponent(modelId)}` : ''}`,
      { method: 'POST' }
    ),

  // Modes
  getModes: () => requestJson<ModeProfile[]>('/modes'),
  saveMode: (mode: Partial<ModeProfile>) =>
    requestJson<ModeProfile>('/modes', { method: 'POST', body: JSON.stringify(mode) }),
  deleteMode: (id: string) => requestJson<void>(`/modes/${encodeURIComponent(id)}`, { method: 'DELETE' }),

  // Workspace
  getTree: (workspacePath: string) =>
    requestJson<WorkspaceNode>(`/workspace/tree?workspacePath=${encodeURIComponent(workspacePath)}`),
  readFile: (workspacePath: string, path: string) =>
    requestJson<{ path: string; content: string }>(
      `/workspace/file?workspacePath=${encodeURIComponent(workspacePath)}&path=${encodeURIComponent(path)}`
    ),
  writeFile: (workspacePath: string, path: string, content: string) =>
    requestJson<{ saved: boolean; path: string }>('/workspace/file', {
      method: 'PUT',
      body: JSON.stringify({ workspacePath, path, content })
    }),
  createFolder: (workspacePath: string, path: string) =>
    requestJson<{ created: boolean }>('/workspace/folder', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, path })
    }),
  renamePath: (workspacePath: string, oldPath: string, newPath: string) =>
    requestJson<{ renamed: boolean }>('/workspace/rename', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, oldPath, newPath })
    }),
  deletePath: (workspacePath: string, path: string) =>
    requestJson<{ deleted: boolean }>(
      `/workspace/path?workspacePath=${encodeURIComponent(workspacePath)}&path=${encodeURIComponent(path)}`,
      { method: 'DELETE' }
    ),
  searchCode: (workspacePath: string, query: string) =>
    requestJson<CodeSearchHit[]>(
      `/workspace/search?workspacePath=${encodeURIComponent(workspacePath)}&query=${encodeURIComponent(query)}`
    ),
  browseFolders: (path?: string) =>
    requestJson<{
      currentPath: string;
      parentPath?: string | null;
      directories: { name: string; fullPath: string }[];
      drives: { name: string; fullPath: string }[];
    }>(`/workspace/browse${path ? `?path=${encodeURIComponent(path)}` : ''}`),

  // Chat & Streaming
  getChatSessions: (workspacePath?: string) =>
    requestJson<ChatSession[]>(
      `/chat/sessions${workspacePath ? `?workspacePath=${encodeURIComponent(workspacePath)}` : ''}`
    ),
  getChatSession: (id: string) => requestJson<ChatSession>(`/chat/sessions/${encodeURIComponent(id)}`),
  createChatSession: (session: Partial<ChatSession>) =>
    requestJson<ChatSession>('/chat/sessions', { method: 'POST', body: JSON.stringify(session) }),
  deleteChatSession: (id: string) =>
    requestJson<void>(`/chat/sessions/${encodeURIComponent(id)}`, { method: 'DELETE' }),

  async streamChatTurn(
    payload: {
      sessionId: string;
      userPrompt: string;
      modeId: string;
      providerId?: string | null;
      modelId?: string | null;
      workspacePath: string;
      activeFilePath?: string | null;
      activeFileContent?: string | null;
      selectedCode?: string | null;
      attachedFiles?: string[];
      planToExecute?: string | null;
      approvedPlanPath?: string | null;
    },
    onEvent: (evt: AgentStreamEvent) => void,
    signal?: AbortSignal
  ): Promise<void> {
    const res = await fetch(`${BASE_URL}/chat/stream`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload),
      signal
    });

    if (!res.ok || !res.body) {
      const txt = await res.text();
      throw new Error(txt || `Chat stream failed (${res.status})`);
    }

    const reader = res.body.getReader();
    const decoder = new TextDecoder();
    let buffer = '';

    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true });

      let sepIdx: number;
      while ((sepIdx = buffer.indexOf('\n\n')) !== -1) {
        const block = buffer.slice(0, sepIdx).trim();
        buffer = buffer.slice(sepIdx + 2);
        if (block.startsWith('data:')) {
          const rawJson = block.slice('data:'.length).trim();
          if (rawJson) {
            try {
              onEvent(JSON.parse(rawJson) as AgentStreamEvent);
            } catch {
              // ignore partial line
            }
          }
        }
      }
    }
  },

  inlineEdit: (payload: {
    workspacePath: string;
    relativeFilePath: string;
    selectedCode: string;
    fullFileContent: string;
    instruction: string;
    providerId?: string | null;
    modelId?: string | null;
  }) =>
    requestJson<{ success: boolean; replacementCode: string; explanation: string; error?: string }>(
      '/chat/inline-edit',
      { method: 'POST', body: JSON.stringify(payload) }
    ),

  // Diffs
  getDiffs: (workspacePath?: string, status?: number) => {
    const qs = new URLSearchParams();
    if (workspacePath) qs.set('workspacePath', workspacePath);
    if (status !== undefined) qs.set('status', String(status));
    return requestJson<PendingDiffChange[]>(`/diffs?${qs.toString()}`);
  },
  acceptDiff: (id: string) => requestJson<PendingDiffChange>(`/diffs/${encodeURIComponent(id)}/accept`, { method: 'POST' }),
  rejectDiff: (id: string) => requestJson<PendingDiffChange>(`/diffs/${encodeURIComponent(id)}/reject`, { method: 'POST' }),
  acceptAllDiffs: (workspacePath: string) =>
    requestJson<{ count: number }>('/diffs/accept-all', { method: 'POST', body: JSON.stringify({ workspacePath }) }),
  rejectAllDiffs: (workspacePath: string) =>
    requestJson<{ count: number }>('/diffs/reject-all', { method: 'POST', body: JSON.stringify({ workspacePath }) }),

  // Git
  getGitStatus: (workspacePath: string) =>
    requestJson<GitStatusSummary>(`/git/status?workspacePath=${encodeURIComponent(workspacePath)}`),
  getGitDiff: (workspacePath: string, path?: string, staged = false) =>
    requestJson<{ diff: string }>(
      `/git/diff?workspacePath=${encodeURIComponent(workspacePath)}${path ? `&path=${encodeURIComponent(path)}` : ''}&staged=${staged}`
    ),
  gitStage: (workspacePath: string, path: string) =>
    requestJson('/git/stage', { method: 'POST', body: JSON.stringify({ workspacePath, path }) }),
  gitStageAll: (workspacePath: string) =>
    requestJson('/git/stage-all', { method: 'POST', body: JSON.stringify({ workspacePath }) }),
  gitUnstage: (workspacePath: string, path: string) =>
    requestJson('/git/unstage', { method: 'POST', body: JSON.stringify({ workspacePath, path }) }),
  gitDiscard: (workspacePath: string, path: string) =>
    requestJson('/git/discard', { method: 'POST', body: JSON.stringify({ workspacePath, path }) }),
  gitCommit: (workspacePath: string, message: string) =>
    requestJson<{ success: boolean; output: string }>('/git/commit', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, message })
    }),
  gitGenerateCommitMessage: (workspacePath: string, providerId?: string | null, modelId?: string | null) =>
    requestJson<{ message: string }>('/git/generate-commit-message', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, providerId, modelId })
    }),
  gitCheckout: (workspacePath: string, branchName: string, createNew: boolean) =>
    requestJson<{ success: boolean; output: string }>('/git/checkout', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, branchName, createNew })
    }),
  gitPush: (workspacePath: string) =>
    requestJson<{ success: boolean; output: string }>('/git/push', {
      method: 'POST',
      body: JSON.stringify({ workspacePath })
    }),
  gitPull: (workspacePath: string) =>
    requestJson<{ success: boolean; output: string }>('/git/pull', {
      method: 'POST',
      body: JSON.stringify({ workspacePath })
    }),
  gitFetch: (workspacePath: string) =>
    requestJson<{ success: boolean; output: string }>('/git/fetch', {
      method: 'POST',
      body: JSON.stringify({ workspacePath })
    }),
  gitGetRemote: (workspacePath: string) =>
    requestJson<{ remoteUrl: string }>(`/git/remote?workspacePath=${encodeURIComponent(workspacePath)}`),
  gitSetRemote: (workspacePath: string, remoteUrl: string) =>
    requestJson<{ success: boolean; output: string }>('/git/remote', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, remoteUrl })
    }),
  gitStash: (workspacePath: string, message?: string) =>
    requestJson<{ success: boolean; output: string }>('/git/stash', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, message })
    }),
  gitStashPop: (workspacePath: string) =>
    requestJson<{ success: boolean; output: string }>('/git/stash-pop', {
      method: 'POST',
      body: JSON.stringify({ workspacePath })
    }),
  gitInit: (workspacePath: string) =>
    requestJson<{ success: boolean; output: string }>('/git/init', {
      method: 'POST',
      body: JSON.stringify({ workspacePath })
    }),

  // Terminal
  runTerminal: (workspacePath: string, command: string) =>
    requestJson<TerminalCommandResult>('/terminal/run', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, command })
    }),
  async streamTerminal(
    workspacePath: string,
    command: string,
    onChunk: (evt: { type: 'stdout' | 'stderr' | 'exit'; text: string; exitCode?: number }) => void,
    signal?: AbortSignal
  ): Promise<void> {
    const res = await fetch(`${BASE_URL}/terminal/stream`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ workspacePath, command }),
      signal
    });
    if (!res.ok || !res.body) {
      throw new Error(`Terminal stream failed (${res.status})`);
    }
    const reader = res.body.getReader();
    const decoder = new TextDecoder();
    let buffer = '';
    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true });
      let sepIdx: number;
      while ((sepIdx = buffer.indexOf('\n\n')) !== -1) {
        const block = buffer.slice(0, sepIdx).trim();
        buffer = buffer.slice(sepIdx + 2);
        if (block.startsWith('data:')) {
          const rawJson = block.slice('data:'.length).trim();
          if (rawJson) {
            try {
              onChunk(JSON.parse(rawJson));
            } catch {}
          }
        }
      }
    }
  },
  resolveTerminalApproval: (approvalId: string, decision: 'approve' | 'allow_always' | 'reject') =>
    requestJson<{ resolved: boolean; decision: string }>(`/terminal/approvals/${encodeURIComponent(approvalId)}`, {
      method: 'POST',
      body: JSON.stringify({ decision })
    }),

  // Customize & Multi-Agent Manager
  getRules: () => requestJson<CustomRule[]>('/customize/rules'),
  saveRule: (rule: Partial<CustomRule>) =>
    requestJson<CustomRule>('/customize/rules', { method: 'POST', body: JSON.stringify(rule) }),
  deleteRule: (id: string) => requestJson<void>(`/customize/rules/${encodeURIComponent(id)}`, { method: 'DELETE' }),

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
  deleteMcpServer: (id: string) => requestJson<void>(`/customize/mcp/${encodeURIComponent(id)}`, { method: 'DELETE' }),

  getAgentJobs: () => requestJson<AgentJob[]>('/agents/jobs'),
  cancelAgentJob: (id: string) =>
    requestJson<{ cancelled: boolean }>(`/agents/jobs/${encodeURIComponent(id)}/cancel`, { method: 'POST' })
};
