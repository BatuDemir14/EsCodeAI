import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { makeRoot, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useWorkspaceStore } from '../../explorer/store';
import { useEditorStore } from '../store';
import { tabLabels } from '../tabLabels';
import { EditorTabs } from './EditorTabs';

const file = (relativePath: string) => ({ relativePath, content: 'x', savedContent: 'x' });

function openMultiRoot(paths: string[]) {
  const workspace = makeWorkspace(['api', 'mobil']);
  useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api' });
  useEditorStore.setState({ openFiles: paths.map(file), activeFilePath: paths[0] });
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('EditorTabs', () => {
  it('shows the root name on tabs whose file name is open from two roots', () => {
    openMultiRoot(['api:README.md', 'mobil:README.md', 'api:src/a.cs']);

    render(<EditorTabs />);

    const tabs = screen.getAllByRole('tab');
    expect(tabs.map((t) => t.textContent)).toEqual(['README.mdapi', 'README.mdmobil', 'a.cs']);
    expect(tabs[0]).toHaveAttribute('title', 'api:README.md');
    expect(tabs[1]).toHaveAttribute('title', 'mobil:README.md');
    expect(screen.getByRole('button', { name: 'Close README.md (api)' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Close README.md (mobil)' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Close a.cs' })).toBeInTheDocument();
  });

  it('shows only the file name while the name is unique, and the root name appears when a twin is opened', () => {
    openMultiRoot(['api:README.md', 'mobil:App.tsx']);
    const { rerender } = render(<EditorTabs />);
    expect(screen.getAllByRole('tab').map((t) => t.textContent)).toEqual(['README.md', 'App.tsx']);

    useEditorStore.setState((s) => ({ openFiles: [...s.openFiles, file('mobil:README.md')] }));
    rerender(<EditorTabs />);

    expect(screen.getAllByRole('tab').map((t) => t.textContent)).toEqual(['README.mdapi', 'App.tsx', 'README.mdmobil']);
  });

  it('closing the tab of one root keeps the same-named tab of the other root', async () => {
    openMultiRoot(['api:README.md', 'mobil:README.md']);
    render(<EditorTabs />);

    await userEvent.click(screen.getByRole('button', { name: 'Close README.md (api)' }));

    expect(useEditorStore.getState().openFiles.map((f) => f.relativePath)).toEqual(['mobil:README.md']);
  });

  it('a single folder keeps plain file-name tabs', () => {
    useWorkspaceStore.setState({ workspacePath: '/ws' });
    useEditorStore.setState({
      openFiles: [file('src/index.ts'), file('test/index.ts')],
      activeFilePath: 'src/index.ts'
    });

    render(<EditorTabs />);

    expect(screen.getAllByRole('tab').map((t) => t.textContent)).toEqual(['index.ts', 'index.ts']);
  });
});

describe('tabLabels', () => {
  it('names the root only for duplicated file names of a multi-root workspace', () => {
    const roots = [makeRoot('api'), makeRoot('mobil')];
    const labels = tabLabels(['api:README.md', 'mobil:README.md', 'mobil:src/App.tsx'], roots);

    expect(labels.get('api:README.md')).toEqual({ name: 'README.md', rootName: 'api' });
    expect(labels.get('mobil:README.md')).toEqual({ name: 'README.md', rootName: 'mobil' });
    expect(labels.get('mobil:src/App.tsx')).toEqual({ name: 'App.tsx', rootName: null });
    expect(tabLabels(['a/x.ts', 'b/x.ts'], [makeRoot('api')]).get('a/x.ts')).toEqual({ name: 'x.ts', rootName: null });
  });
});
