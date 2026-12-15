import type { ChatForkResult } from '../types/sessions';
import { requestJson } from './http';

const sessionUrl = (id: string) => `/chat/sessions/${encodeURIComponent(id)}`;

/** Chat session management (issue #60): rename, pin and fork. */
export const chatSessionsApi = {
  /** Renames a session; its place in the history does not change. */
  renameChatSession: (id: string, title: string) =>
    requestJson<{ id: string; title: string }>(`${sessionUrl(id)}/title`, {
      method: 'PUT',
      body: JSON.stringify({ title })
    }),
  /** Pins (or unpins) a session; pinned sessions are listed first. */
  setChatSessionPinned: (id: string, pinned: boolean) =>
    requestJson<{ id: string; isPinned: boolean }>(`${sessionUrl(id)}/pinned`, {
      method: 'PUT',
      body: JSON.stringify({ pinned })
    }),
  /** New session with the messages before `messageId`; the original and the files are not changed. */
  forkChatSession: (id: string, messageId: string) =>
    requestJson<ChatForkResult>(`${sessionUrl(id)}/fork`, { method: 'POST', body: JSON.stringify({ messageId }) })
};
