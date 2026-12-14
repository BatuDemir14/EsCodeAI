import type {
  DiagnosticsSnapshot,
  DiagnosticsStatus,
  DiagnosticsStreamEvent,
  LanguageServerLanguage
} from '../types/diagnostics';
import { apiFetch, requestJson } from './http';
import { readSseStream } from './sse';

const query = (workspacePath: string, path?: string) =>
  `workspacePath=${encodeURIComponent(workspacePath)}${path ? `&path=${encodeURIComponent(path)}` : ''}`;

export const diagnosticsApi = {
  /** Diagnostics of one root (only files that have any), or of one of its files. */
  snapshot: (workspacePath: string, path?: string) =>
    requestJson<DiagnosticsSnapshot>(`/diagnostics?${query(workspacePath, path)}`),
  status: (workspacePath: string) => requestJson<DiagnosticsStatus>(`/diagnostics/status?${query(workspacePath)}`),
  /** Tells the backend a file was opened or saved; it syncs the file from disk to its language server. */
  syncDocument: (workspacePath: string, path: string) =>
    requestJson<DiagnosticsStatus>('/diagnostics/documents', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, path })
    }),
  /** The user's approval to start the language server of `language` for a root. */
  startServer: (workspacePath: string, language: LanguageServerLanguage) =>
    requestJson<DiagnosticsStatus>('/diagnostics/servers/start', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, language })
    }),
  /** Stops the language servers of a root (all of them without `language`). */
  stopServers: (workspacePath: string, language?: LanguageServerLanguage) =>
    requestJson<unknown>('/diagnostics/servers/stop', {
      method: 'POST',
      body: JSON.stringify(language ? { workspacePath, language } : { workspacePath })
    }),
  /**
   * Follows the diagnostics stream of every root until it ends. `onOpen` runs once the connection is up.
   * Throws when the stream cannot be opened.
   */
  async stream(
    onEvent: (evt: DiagnosticsStreamEvent) => void,
    signal?: AbortSignal,
    onOpen?: () => void
  ): Promise<void> {
    const res = await apiFetch('/diagnostics/stream', { signal });
    if (!res.ok || !res.body) {
      throw new Error(`Diagnostics stream failed (${res.status})`);
    }
    onOpen?.();
    await readSseStream<DiagnosticsStreamEvent>(res.body, onEvent);
  }
};
