import type { SessionExportFiles, TurnTraceRecord } from '../types/traces';
import { apiFetch, requestJson } from './http';

export const tracesApi = {
  /** The trace of the turn behind a message; null when none is stored (older turns, pruned traces). */
  async getMessageTrace(messageId: string): Promise<TurnTraceRecord | null> {
    const res = await apiFetch(`/chat/messages/${encodeURIComponent(messageId)}/trace`);
    if (res.status === 404) return null;
    if (!res.ok) throw new Error(`İz alınamadı (HTTP ${res.status})`);
    return (await res.json()) as TurnTraceRecord;
  },
  /** The redacted export (JSON and Markdown) of a session. */
  exportSession: (sessionId: string) =>
    requestJson<SessionExportFiles>(`/chat/sessions/${encodeURIComponent(sessionId)}/export`)
};
