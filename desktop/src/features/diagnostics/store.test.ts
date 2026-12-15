import { beforeEach, describe, expect, it, vi } from 'vitest';
import { diagnosticsApi } from '../../services/diagnosticsApi';
import { useToastStore } from '../../shared/stores/toastStore';
import { makeDiagnostic, makeServerStatus } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import { selectFileDiagnostics, useDiagnosticsStore } from './store';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('diagnostics store', () => {
  it('loads snapshot and server status of every root', async () => {
    const d = makeDiagnostic();
    vi.spyOn(diagnosticsApi, 'snapshot').mockImplementation(async (p) => ({
      workspacePath: p,
      files: p === '/ws/api' ? [{ path: 'src/a.ts', diagnostics: [d] }] : []
    }));
    vi.spyOn(diagnosticsApi, 'status').mockImplementation(async (p) => ({
      workspacePath: p,
      servers: [makeServerStatus()]
    }));

    await useDiagnosticsStore.getState().loadRoots(['/ws/api', '/ws/web']);

    const s = useDiagnosticsStore.getState();
    expect(selectFileDiagnostics(s, '/ws/api', 'src/a.ts')).toEqual([d]);
    expect(s.files['/ws/web']).toEqual({});
    expect(s.servers['/ws/web']).toEqual([makeServerStatus()]);
  });

  it('applies stream events and clears a file with an empty list', () => {
    const store = useDiagnosticsStore.getState();
    const d = makeDiagnostic();
    store.applyEvent({ type: 'diagnostics', workspacePath: '/ws', path: 'a.ts', diagnostics: [d] }, ['/ws']);
    expect(selectFileDiagnostics(useDiagnosticsStore.getState(), '/ws', 'a.ts')).toEqual([d]);

    store.applyEvent({ type: 'diagnostics', workspacePath: '/ws', path: 'a.ts', diagnostics: [] }, ['/ws']);
    expect(selectFileDiagnostics(useDiagnosticsStore.getState(), '/ws', 'a.ts')).toEqual([]);
    expect(useDiagnosticsStore.getState().files['/ws']).toEqual({});
  });

  it('does not complain when the backend cannot sync a document or load diagnostics', async () => {
    vi.spyOn(diagnosticsApi, 'syncDocument').mockRejectedValue(new Error('HTTP 404'));
    vi.spyOn(diagnosticsApi, 'snapshot').mockRejectedValue(new Error('HTTP 404'));
    vi.spyOn(diagnosticsApi, 'status').mockRejectedValue(new Error('HTTP 404'));

    await useDiagnosticsStore.getState().syncDocument('/ws', 'a.ts');
    await useDiagnosticsStore.getState().loadRoots(['/ws']);

    expect(useToastStore.getState().message).toBeFalsy();
    expect(useDiagnosticsStore.getState().servers).toEqual({});
  });

  it('starts a server on approval, re-syncs the open files and keeps the new status', async () => {
    const running = [makeServerStatus({ state: 'starting' })];
    const start = vi.spyOn(diagnosticsApi, 'startServer').mockResolvedValue({ workspacePath: '/ws', servers: running });
    const sync = vi.spyOn(diagnosticsApi, 'syncDocument').mockResolvedValue({ workspacePath: '/ws', servers: running });
    vi.spyOn(diagnosticsApi, 'snapshot').mockResolvedValue({ workspacePath: '/ws', files: [] });
    vi.spyOn(diagnosticsApi, 'status').mockResolvedValue({ workspacePath: '/ws', servers: running });

    await useDiagnosticsStore.getState().startServer('/ws', 'typescript', ['src/a.ts']);

    expect(start).toHaveBeenCalledWith('/ws', 'typescript');
    expect(sync).toHaveBeenCalledWith('/ws', 'src/a.ts');
    expect(useDiagnosticsStore.getState().servers['/ws']).toEqual(running);
  });

  it('reports a server that could not be started', async () => {
    vi.spyOn(diagnosticsApi, 'startServer').mockRejectedValue(new Error('not installed'));
    await useDiagnosticsStore.getState().startServer('/ws', 'csharp');
    expect(useToastStore.getState().message).toBe('Dil sunucusu başlatılamadı: not installed');
  });
});
