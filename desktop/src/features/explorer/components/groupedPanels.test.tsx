import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { makeDiff, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import type { CodeSearchHit } from '../../../types/api';
import { PendingDiffsPanel } from '../../editor/components/PendingDiffsPanel';
import { useEditorStore } from '../../editor/store';
import { useWorkspaceStore } from '../store';
import { SearchPanel } from './SearchPanel';

function openTwoRoots() {
  const workspace = makeWorkspace(['api', 'mobil']);
  useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api' });
}

const hit = (rootName: string, relativePath: string, lineNumber: number): CodeSearchHit => ({
  rootId: `root-${rootName}`,
  rootName,
  relativePath: `${rootName}:${relativePath}`,
  lineNumber,
  linePreview: 'OrderController'
});

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('SearchPanel', () => {
  it('groups the results by root and opens a hit from its own root', async () => {
    openTwoRoots();
    const searchCode = vi
      .fn()
      .mockResolvedValue([hit('api', 'src/a.cs', 3), hit('mobil', 'App.tsx', 7), hit('api', 'README.md', 1)]);
    const openFile = vi.fn().mockResolvedValue(undefined);
    useWorkspaceStore.setState({ searchCode });
    useEditorStore.setState({ openFile });
    render(<SearchPanel />);

    await userEvent.type(screen.getByPlaceholderText('Search symbols or text...'), 'Order{Enter}');

    const api = within(await screen.findByRole('region', { name: 'Results in api' }));
    const mobil = within(screen.getByRole('region', { name: 'Results in mobil' }));
    expect(api.getByText('src/a.cs:3')).toBeInTheDocument();
    expect(api.getByText('README.md:1')).toBeInTheDocument();
    expect(api.queryByText('App.tsx:7')).not.toBeInTheDocument();
    expect(mobil.getByText('App.tsx:7')).toBeInTheDocument();

    await userEvent.click(mobil.getByText('App.tsx:7'));
    expect(openFile).toHaveBeenCalledExactlyOnceWith('mobil:App.tsx');
  });

  it('a single folder lists the results without root headings', async () => {
    useWorkspaceStore.setState({
      workspacePath: '/ws',
      searchCode: vi.fn().mockResolvedValue([{ relativePath: 'src/a.ts', lineNumber: 2, linePreview: 'x' }])
    });
    render(<SearchPanel />);

    await userEvent.type(screen.getByPlaceholderText('Search symbols or text...'), 'x{Enter}');

    expect(await screen.findByText('src/a.ts:2')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Results' }).querySelector('.group-heading')).toBeNull();
  });
});

describe('PendingDiffsPanel', () => {
  it('groups pending diffs by root', () => {
    openTwoRoots();
    useEditorStore.setState({
      pendingDiffs: [
        makeDiff({ id: 'd1', workspacePath: '/ws/api', rootId: 'root-api', relativePath: 'src/a.cs' }),
        makeDiff({ id: 'd2', workspacePath: '/ws/mobil', relativePath: 'App.tsx' }),
        makeDiff({ id: 'd3', workspacePath: '/ws/api', rootId: 'root-api', relativePath: 'README.md' })
      ]
    });

    render(<PendingDiffsPanel />);

    const api = within(screen.getByRole('region', { name: 'Pending changes in api' }));
    const mobil = within(screen.getByRole('region', { name: 'Pending changes in mobil' }));
    expect(api.getByText('src/a.cs')).toBeInTheDocument();
    expect(api.getByText('README.md')).toBeInTheDocument();
    expect(api.queryByText('App.tsx')).not.toBeInTheDocument();
    expect(mobil.getByText('App.tsx')).toBeInTheDocument();
    expect(mobil.getAllByRole('button', { name: 'Accept' })).toHaveLength(1);
  });

  it('a single folder lists the diffs without root headings', () => {
    useWorkspaceStore.setState({ workspacePath: '/ws' });
    useEditorStore.setState({ pendingDiffs: [makeDiff()] });

    const { container } = render(<PendingDiffsPanel />);

    expect(screen.getByText('src/app.ts')).toBeInTheDocument();
    expect(container.querySelector('.group-heading')).toBeNull();
  });
});
