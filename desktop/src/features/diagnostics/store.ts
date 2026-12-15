import { create } from 'zustand';
import { diagnosticsApi } from '../../services/diagnosticsApi';
import { errorMessage } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';
import type {
  DiagnosticsStatus,
  DiagnosticsStreamEvent,
  FileDiagnostic,
  LanguageServerLanguage
} from '../../types/diagnostics';
import { applySnapshot, normalizeRel, reduceStreamEvent, retainRoots } from './model';
import type { DiagnosticsData } from './model';

export interface DiagnosticsState extends DiagnosticsData {
  /** Applies one event of the diagnostics stream (ignored unless its folder is one of `openRootPaths`). */
  applyEvent: (evt: DiagnosticsStreamEvent, openRootPaths: readonly string[]) => void;
  /** Fetches the snapshot and the server status of each root. Failures are silent (older backend). */
  loadRoots: (rootPaths: readonly string[]) => Promise<void>;
  /** Forgets roots that are no longer open. */
  retainRoots: (rootPaths: readonly string[]) => void;
  /** A file was opened or saved: lets the backend sync it to its language server. Never fails loudly. */
  syncDocument: (rootPath: string, rel: string) => Promise<void>;
  /** The user approved starting a language server for a root; `openRels` (files open in the editor) are re-synced. */
  startServer: (rootPath: string, language: LanguageServerLanguage, openRels?: readonly string[]) => Promise<void>;
}

export const useDiagnosticsStore = create<DiagnosticsState>((set, get) => {
  const putStatus = (rootPath: string, status: DiagnosticsStatus | undefined) => {
    if (status && Array.isArray(status.servers)) {
      set((s) => ({ servers: { ...s.servers, [rootPath]: status.servers } }));
    }
  };

  return {
    files: {},
    servers: {},

    applyEvent: (evt, openRootPaths) =>
      set((s) => {
        const next = reduceStreamEvent(s, evt, openRootPaths);
        return next === s ? s : { files: next.files, servers: next.servers };
      }),

    loadRoots: async (rootPaths) => {
      await Promise.all(
        rootPaths.map(async (rootPath) => {
          const [snapshot, status] = await Promise.all([
            diagnosticsApi.snapshot(rootPath).catch(() => null),
            diagnosticsApi.status(rootPath).catch(() => null)
          ]);
          if (snapshot) set((s) => applySnapshot(s, rootPath, snapshot));
          if (status) putStatus(rootPath, status);
        })
      );
    },

    retainRoots: (rootPaths) => set((s) => retainRoots(s, rootPaths)),

    syncDocument: async (rootPath, rel) => {
      try {
        putStatus(rootPath, await diagnosticsApi.syncDocument(rootPath, normalizeRel(rel)));
      } catch {
        // The backend may be older or have diagnostics turned off: nothing to tell the user.
      }
    },

    startServer: async (rootPath, language, openRels = []) => {
      try {
        putStatus(rootPath, await diagnosticsApi.startServer(rootPath, language));
        // Files that are already open need a sync so the new server reports on them.
        await Promise.all(openRels.map((rel) => get().syncDocument(rootPath, rel)));
        await get().loadRoots([rootPath]);
      } catch (err: unknown) {
        showToast(`Dil sunucusu başlatılamadı: ${errorMessage(err)}`);
      }
    }
  };
});

const NONE: FileDiagnostic[] = [];

/** Diagnostics of one file of a root (a stable empty list when there are none). */
export function selectFileDiagnostics(data: DiagnosticsData, rootPath: string, rel: string): FileDiagnostic[] {
  return data.files[rootPath]?.[normalizeRel(rel)] ?? NONE;
}
