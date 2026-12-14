import { render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useEditorStore } from '../../features/editor/store';
import { useWorkspaceStore } from '../../features/explorer/store';
import { useGitStore } from '../../features/git/store';
import { makeChange, makeRepo, makeWorkspace } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import { StatusBar } from './StatusBar';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('StatusBar', () => {
  it('shows the root and branch of the active file in a multi-root workspace', () => {
    const workspace = makeWorkspace(['api', 'mobil']);
    useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api' });
    useGitStore.setState({
      repos: [makeRepo('api'), makeRepo('mobil', { branch: 'develop', changes: [makeChange('App.tsx')] })]
    });
    useEditorStore.setState({ activeFilePath: 'mobil:App.tsx' });

    const { rerender } = render(<StatusBar />);
    expect(screen.getByLabelText('Project mobil, branch develop')).toHaveTextContent('mobil · develop (1 changed)');

    useEditorStore.setState({ activeFilePath: 'api:src/a.cs' });
    rerender(<StatusBar />);
    expect(screen.getByLabelText('Project api, branch main')).toHaveTextContent('api · main');
  });

  it('says no-git for a file of a root that is not a repository', () => {
    const workspace = makeWorkspace(['api', 'docs']);
    useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api' });
    useGitStore.setState({ repos: [makeRepo('api'), makeRepo('docs', { isRepo: false, branch: '' })] });
    useEditorStore.setState({ activeFilePath: 'docs:readme.md' });

    render(<StatusBar />);

    expect(screen.getByLabelText('Project docs, branch none')).toHaveTextContent('docs · no-git');
  });

  it('a single folder shows only the branch, as before', () => {
    useWorkspaceStore.setState({ workspacePath: '/ws' });
    useGitStore.setState({ repos: [makeRepo('ws', { rootId: '', rootPath: '/ws', changes: [makeChange('a.ts')] })] });
    useEditorStore.setState({ activeFilePath: 'a.ts' });

    const { container } = render(<StatusBar />);

    expect(container.querySelector('.status-item')?.textContent).toBe('main (1 changed)');
  });
});
