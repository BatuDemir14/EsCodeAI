import type {
  CheckpointList,
  CheckpointPreview,
  CheckpointRestoreMode,
  CheckpointRestoreResult
} from '../types/checkpoints';
import { apiFetch, requestJson } from './http';

const base = (sessionId: string) => `/chat/sessions/${encodeURIComponent(sessionId)}/checkpoints`;

export const checkpointsApi = {
  list: (sessionId: string) => requestJson<CheckpointList>(base(sessionId)),

  /** The files a restore would change right now. */
  preview: (sessionId: string, checkpointId: string) =>
    requestJson<CheckpointPreview>(`${base(sessionId)}/${encodeURIComponent(checkpointId)}/preview`),

  /**
   * Restores the workspace to the checkpoint. A refused or failed restore (409/404/503) still carries a result
   * with its status and message, so it is returned rather than thrown.
   */
  async restore(
    sessionId: string,
    checkpointId: string,
    mode: CheckpointRestoreMode
  ): Promise<CheckpointRestoreResult> {
    const res = await apiFetch(`${base(sessionId)}/${encodeURIComponent(checkpointId)}/restore`, {
      method: 'POST',
      body: JSON.stringify({ mode })
    });
    const body: unknown = await res.json().catch(() => null);
    if (body && typeof body === 'object' && 'status' in body) return body as CheckpointRestoreResult;
    const error = body && typeof body === 'object' && 'error' in body ? String(body.error) : `HTTP ${res.status}`;
    return { status: 'Failed', message: error };
  }
};
