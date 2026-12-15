import type { AgentStreamEvent, ChatCompactionResult, ChatSession } from '../types/api';
import type { PermissionMode } from '../types/permissions';
import { apiFetch, requestJson } from './http';
import { readSseStream } from './sse';

export interface ChatTurnPayload {
  sessionId: string;
  userPrompt: string;
  modeId: string;
  providerId?: string | null;
  modelId?: string | null;
  workspacePath: string;
  /** Run the turn against a stored workspace (all of its roots) instead of the single folder. */
  workspaceId?: string | null;
  activeFilePath?: string | null;
  activeFileContent?: string | null;
  selectedCode?: string | null;
  attachedFiles?: string[];
  planToExecute?: string | null;
  approvedPlanPath?: string | null;
  /** 'off' | 'low' | 'medium' | 'high'; omitted = off. */
  thinkingLevel?: string;
  /** Permission mode of the session (issue #55); stored with it. Omitted = the stored mode / the settings default. */
  permissionMode?: PermissionMode;
}

export const chatApi = {
  getChatSessions: (workspacePath?: string) =>
    requestJson<ChatSession[]>(
      `/chat/sessions${workspacePath ? `?workspacePath=${encodeURIComponent(workspacePath)}` : ''}`
    ),
  getChatSessionsForWorkspace: (workspaceId: string) =>
    requestJson<ChatSession[]>(`/chat/sessions?workspaceId=${encodeURIComponent(workspaceId)}`),
  getChatSession: (id: string) => requestJson<ChatSession>(`/chat/sessions/${encodeURIComponent(id)}`),
  createChatSession: (session: Partial<ChatSession>) =>
    requestJson<ChatSession>('/chat/sessions', { method: 'POST', body: JSON.stringify(session) }),
  deleteChatSession: (id: string) =>
    requestJson<void>(`/chat/sessions/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  /** Stores the session's permission mode (issue #55) without running a turn. */
  setSessionPermissionMode: (id: string, mode: PermissionMode) =>
    requestJson<{ id: string; permissionMode: PermissionMode }>(
      `/chat/sessions/${encodeURIComponent(id)}/permission-mode`,
      { method: 'PUT', body: JSON.stringify({ mode }) }
    ),
  /** Summarises the oldest messages of the session now; they stay stored and visible. */
  compactChatSession: (id: string) =>
    requestJson<ChatCompactionResult>(`/chat/sessions/${encodeURIComponent(id)}/compact`, { method: 'POST' }),

  async streamChatTurn(
    payload: ChatTurnPayload,
    onEvent: (evt: AgentStreamEvent) => void,
    signal?: AbortSignal
  ): Promise<void> {
    const res = await apiFetch('/chat/stream', {
      method: 'POST',
      body: JSON.stringify(payload),
      signal
    });

    if (!res.ok || !res.body) {
      const txt = await res.text();
      throw new Error(txt || `Chat stream failed (${res.status})`);
    }

    await readSseStream<AgentStreamEvent>(res.body, onEvent);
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
    )
};
