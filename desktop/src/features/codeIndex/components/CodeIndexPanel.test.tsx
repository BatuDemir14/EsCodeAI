import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { indexApi } from '../../../services/indexApi';
import { makeIndexStatus, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useCodeGraphStore } from '../../codeGraph/store';
import { useWorkspaceStore } from '../../explorer/store';
import { CodeIndexPanel } from './CodeIndexPanel';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('CodeIndexPanel', () => {
  it('offers to index a project that has no index and starts the build', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    vi.spyOn(indexApi, 'status').mockResolvedValue(makeIndexStatus());
    const build = vi.spyOn(indexApi, 'build').mockResolvedValue(makeIndexStatus({ exists: true, state: 'ready' }));

    render(<CodeIndexPanel />);

    expect(await screen.findByText('Bu proje henüz indekslenmedi.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'İndeksle' }));

    expect(build).toHaveBeenCalledWith('/ws/api', false);
  });

  it('shows the counts of an existing index with rebuild and delete actions', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    vi.spyOn(indexApi, 'status').mockResolvedValue(
      makeIndexStatus({ exists: true, state: 'ready', fileCount: 604, symbolCount: 3258 })
    );
    const build = vi.spyOn(indexApi, 'build').mockResolvedValue(makeIndexStatus({ exists: true, state: 'ready' }));
    const remove = vi.spyOn(indexApi, 'remove').mockResolvedValue(makeIndexStatus());
    vi.spyOn(window, 'confirm').mockReturnValue(true);

    render(<CodeIndexPanel />);

    expect(await screen.findByText('604 dosya · 3.258 sembol')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'İndeksle' })).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Yeniden indeksle' }));
    expect(build).toHaveBeenCalledWith('/ws/api', true);

    await userEvent.click(screen.getByRole('button', { name: 'İndeksi sil' }));
    expect(remove).toHaveBeenCalledWith('/ws/api');
    await waitFor(() => expect(screen.getByRole('button', { name: 'İndeksle' })).toBeInTheDocument());
  });

  it('does not delete when the confirmation is declined', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    vi.spyOn(indexApi, 'status').mockResolvedValue(makeIndexStatus({ exists: true, state: 'ready' }));
    const remove = vi.spyOn(indexApi, 'remove');
    vi.spyOn(window, 'confirm').mockReturnValue(false);

    render(<CodeIndexPanel />);
    await userEvent.click(await screen.findByRole('button', { name: 'İndeksi sil' }));

    expect(remove).not.toHaveBeenCalled();
  });

  it('shows progress and disables rebuilding while a build runs', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    vi.spyOn(indexApi, 'status').mockResolvedValue(
      makeIndexStatus({ exists: true, state: 'indexing', progressProcessed: 12, progressTotal: 40 })
    );

    render(<CodeIndexPanel />);

    expect(await screen.findByText('İndeksleniyor… 12 / 40 dosya')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Yeniden indeksle' })).toBeDisabled();
  });

  it('has one row per root of a multi-root workspace, named after the root', async () => {
    const workspace = makeWorkspace(['api', 'mobil']);
    useWorkspaceStore.setState({
      workspaceId: workspace.id,
      roots: workspace.roots,
      workspacePath: workspace.roots[0].path
    });
    vi.spyOn(indexApi, 'status').mockImplementation(async (p) =>
      makeIndexStatus({
        rootPath: p,
        exists: p === workspace.roots[0].path,
        state: p === workspace.roots[0].path ? 'ready' : 'none'
      })
    );
    const build = vi.spyOn(indexApi, 'build').mockResolvedValue(makeIndexStatus({ state: 'queued' }));

    render(<CodeIndexPanel />);

    expect(await screen.findByRole('button', { name: 'api: Yeniden indeksle' })).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'mobil: İndeksle' }));
    expect(build).toHaveBeenCalledWith(workspace.roots[1].path, false);
  });

  it('renders nothing without an open folder', () => {
    const { container } = render(<CodeIndexPanel />);

    expect(container).toBeEmptyDOMElement();
  });

  it('opens the code graph view from the index strip', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws/api' });
    vi.spyOn(indexApi, 'status').mockResolvedValue(makeIndexStatus({ exists: true, state: 'ready' }));

    render(<CodeIndexPanel />);
    await userEvent.click(await screen.findByRole('button', { name: 'Kod Grafiğini aç' }));

    expect(useCodeGraphStore.getState().isOpen).toBe(true);
  });
});
