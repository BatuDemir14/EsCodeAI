import { useEffect, useRef } from 'react';
import { diagnosticsApi } from '../../services/diagnosticsApi';
import { useWorkspaceRoots, workspaceRoots } from '../explorer/store';
import { useDiagnosticsStore } from './store';
import { runDiagnosticsStream } from './streamLoop';

const currentRootPaths = () => workspaceRoots().map((r) => r.path);

/**
 * Keeps the diagnostics of the open roots up to date: loads snapshot and server status of every root that is
 * opened, stops the language servers of every root that is closed, and follows the diagnostics stream while a
 * workspace is open.
 */
export function useDiagnosticsSync(): void {
  const roots = useWorkspaceRoots();
  const rootKey = roots.map((r) => r.path).join('\n');
  const previous = useRef<string[]>([]);
  const hasRoots = rootKey !== '';

  useEffect(() => {
    const now = rootKey ? rootKey.split('\n') : [];
    const before = previous.current;
    previous.current = now;
    const store = useDiagnosticsStore.getState();
    const removed = before.filter((p) => !now.includes(p));
    for (const path of removed) void diagnosticsApi.stopServers(path).catch(() => undefined);
    if (removed.length > 0) store.retainRoots(now);
    const added = now.filter((p) => !before.includes(p));
    if (added.length > 0) void store.loadRoots(added);
  }, [rootKey]);

  useEffect(() => {
    if (!hasRoots) return;
    const controller = new AbortController();
    void runDiagnosticsStream(controller.signal, {
      onEvent: (evt) => useDiagnosticsStore.getState().applyEvent(evt, currentRootPaths()),
      // Events sent while the stream was down are lost: catch up from the snapshots.
      onOpen: (reconnect) => {
        if (reconnect) void useDiagnosticsStore.getState().loadRoots(currentRootPaths());
      }
    });
    return () => controller.abort();
  }, [hasRoots]);
}
