import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { diagnosticsApi } from '../../../services/diagnosticsApi';
import { makeDiagnostic, makeServerStatus, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useEditorStore } from '../../editor/store';
import { useWorkspaceStore } from '../../explorer/store';
import { useDiagnosticsStore } from '../store';
import { ProblemsPanel } from './ProblemsPanel';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('ProblemsPanel', () => {
  it('says there are no problems when no file has diagnostics', () => {
    useWorkspaceStore.setState({ workspacePath: '/ws' });
    render(<ProblemsPanel />);
    expect(screen.getByText('Sorun bulunamadı.')).toBeInTheDocument();
  });

  it('groups problems by root and file with counts in a multi-root workspace', () => {
    const workspace = makeWorkspace(['api', 'web']);
    useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api' });
    useDiagnosticsStore.setState({
      files: {
        '/ws/api': { 'Program.cs': [makeDiagnostic({ message: 'CS err', source: 'csharp', code: 'CS0103' })] },
        '/ws/web': {
          'src/a.ts': [
            makeDiagnostic({ severity: 'warning', message: 'unused', line: 1, column: 2 }),
            makeDiagnostic({ message: 'bad type' })
          ]
        }
      }
    });

    render(<ProblemsPanel />);

    const api = screen.getByRole('region', { name: 'Sorunlar: api' });
    expect(within(api).getByText('api')).toBeInTheDocument();
    expect(within(api).getByLabelText('Program.cs: 1 hata, 0 uyarı')).toBeInTheDocument();
    expect(within(api).getByText('csharp CS0103')).toBeInTheDocument();

    const web = screen.getByRole('region', { name: 'Sorunlar: web' });
    expect(within(web).getByLabelText('src/a.ts: 1 hata, 1 uyarı')).toBeInTheDocument();
    const rows = within(web).getAllByRole('button');
    // Errors before warnings.
    expect(rows.map((r) => r.textContent)).toEqual([
      expect.stringContaining('bad type'),
      expect.stringContaining('unused')
    ]);
    expect(rows[1]).toHaveTextContent('[1:2]');
    expect(screen.queryByText('Sorun bulunamadı.')).toBeNull();
  });

  it('opens the file at the line of a clicked problem (address with the root name when several roots are open)', async () => {
    const workspace = makeWorkspace(['api', 'web']);
    useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api' });
    useDiagnosticsStore.setState({ files: { '/ws/web': { 'src/a.ts': [makeDiagnostic({ line: 42 })] } } });
    const openFile = vi.fn(async () => undefined);
    useEditorStore.setState({ openFile });

    render(<ProblemsPanel />);
    await userEvent.click(screen.getByText("Type 'string' is not assignable to type 'number'."));

    expect(openFile).toHaveBeenCalledWith('web:src/a.ts', 42);
  });

  it('uses the plain path and no root heading for a single folder', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws' });
    useDiagnosticsStore.setState({ files: { '/ws': { 'a.ts': [makeDiagnostic({ line: 7 })] } } });
    const openFile = vi.fn(async () => undefined);
    useEditorStore.setState({ openFile });

    render(<ProblemsPanel />);
    expect(screen.getByRole('region', { name: 'Sorunlar' })).toBeInTheDocument();
    expect(screen.queryByText('ws')).toBeNull();
    await userEvent.click(screen.getByRole('button'));

    expect(openFile).toHaveBeenCalledWith('a.ts', 7);
  });

  it('shows server states, the install hint, and starts a server that needs approval', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws' });
    useDiagnosticsStore.setState({
      servers: {
        '/ws': [
          makeServerStatus({ state: 'approval_required' }),
          makeServerStatus({
            language: 'csharp',
            displayName: 'C#',
            state: 'not_installed',
            command: 'csharp-ls',
            installHint: 'dotnet tool install --global csharp-ls'
          })
        ]
      }
    });
    useEditorStore.setState({ openFiles: [{ relativePath: 'a.ts', content: '', savedContent: '' }] });
    const start = vi
      .spyOn(diagnosticsApi, 'startServer')
      .mockResolvedValue({ workspacePath: '/ws', servers: [makeServerStatus({ state: 'running' })] });
    const sync = vi.spyOn(diagnosticsApi, 'syncDocument').mockResolvedValue({ workspacePath: '/ws', servers: [] });
    vi.spyOn(diagnosticsApi, 'snapshot').mockResolvedValue({ workspacePath: '/ws', files: [] });
    vi.spyOn(diagnosticsApi, 'status').mockRejectedValue(new Error('x'));

    render(<ProblemsPanel />);

    expect(screen.getByText(/onay gerekli/)).toBeInTheDocument();
    expect(screen.getByText('dotnet tool install --global csharp-ls')).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: /dil sunucusunu başlat/ })).toHaveLength(1);
    expect(screen.getByText('Sorun bulunamadı.')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'TypeScript dil sunucusunu başlat' }));

    expect(start).toHaveBeenCalledWith('/ws', 'typescript');
    expect(sync).toHaveBeenCalledWith('/ws', 'a.ts');
  });
});
