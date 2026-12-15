import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeChange, makeRepo, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useWorkspaceStore } from '../../explorer/store';
import { useGitStore } from '../store';
import { GitPanel } from './GitPanel';

let refresh: ReturnType<typeof vi.fn>;

function openTwoRepos() {
  const workspace = makeWorkspace(['api', 'mobil']);
  useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api', refresh });
  useGitStore.setState({
    repos: [
      makeRepo('api', {
        changes: [
          makeChange('src/a.cs'),
          makeChange('README.md', { isStaged: true, indexStatus: 'M', workTreeStatus: ' ' })
        ]
      }),
      makeRepo('mobil', { branch: 'develop', branches: ['develop', 'main'], changes: [makeChange('App.tsx')] })
    ]
  });
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  refresh = vi.fn().mockResolvedValue(undefined);
});

describe('GitPanel', () => {
  it('draws one group per repository, each with its own branch and changes', () => {
    openTwoRepos();

    render(<GitPanel />);

    const groups = screen.getAllByRole('region');
    expect(groups.map((g) => g.getAttribute('aria-label'))).toEqual(['Repository api', 'Repository mobil']);

    const api = within(screen.getByRole('region', { name: 'Repository api' }));
    expect(api.getByRole('combobox', { name: 'Branch of api' })).toHaveValue('main');
    expect(api.getByText('src/a.cs')).toBeInTheDocument();
    expect(api.getByText('STAGED CHANGES (1)')).toBeInTheDocument();
    expect(api.getByText('CHANGES (1)')).toBeInTheDocument();
    expect(api.queryByText('App.tsx')).not.toBeInTheDocument();

    const mobil = within(screen.getByRole('region', { name: 'Repository mobil' }));
    expect(mobil.getByRole('combobox', { name: 'Branch of mobil' })).toHaveValue('develop');
    expect(mobil.getByText('App.tsx')).toBeInTheDocument();
    expect(mobil.queryByText('src/a.cs')).not.toBeInTheDocument();
    expect(mobil.getByRole('textbox', { name: 'Commit message for mobil' })).toBeInTheDocument();
  });

  it('draws a root that is not a repository as "Git reposu değil", with no commit box', async () => {
    const workspace = makeWorkspace(['api', 'docs']);
    useWorkspaceStore.setState({
      workspaceId: workspace.id,
      roots: workspace.roots,
      workspacePath: '/ws/api',
      refresh
    });
    useGitStore.setState({ repos: [makeRepo('api'), makeRepo('docs', { isRepo: false, branch: '', branches: [] })] });
    const init = vi.spyOn(apiClient, 'gitInit').mockResolvedValue({ success: true, output: '' });

    render(<GitPanel />);

    const docs = within(screen.getByRole('region', { name: 'Repository docs' }));
    expect(docs.getAllByText(/Git reposu değil/).length).toBeGreaterThan(0);
    expect(docs.queryByRole('textbox')).not.toBeInTheDocument();
    expect(docs.queryByRole('combobox')).not.toBeInTheDocument();
    expect(within(screen.getByRole('region', { name: 'Repository api' })).getByRole('combobox')).toHaveValue('main');

    // The plain folder can be turned into a repository, and only that folder.
    await userEvent.click(docs.getByRole('button', { name: /Initialize Git Repository/ }));
    expect(init).toHaveBeenCalledExactlyOnceWith('/ws/docs');
  });

  it('stage, commit and push act on the repository of their own group only', async () => {
    openTwoRepos();
    const stage = vi.spyOn(apiClient, 'gitStage').mockResolvedValue(undefined as never);
    const commit = vi.spyOn(apiClient, 'gitCommit').mockResolvedValue({ success: true, output: 'ok' });
    const push = vi.spyOn(apiClient, 'gitPush').mockResolvedValue({ success: true, output: 'ok' });
    render(<GitPanel />);
    const api = within(screen.getByRole('region', { name: 'Repository api' }));
    const mobil = within(screen.getByRole('region', { name: 'Repository mobil' }));

    await userEvent.click(mobil.getByRole('button', { name: 'Stage' }));
    await userEvent.type(mobil.getByRole('textbox', { name: 'Commit message for mobil' }), 'mobil: fix');
    // The message typed for "mobil" is not shared with "api".
    expect(api.getByRole('textbox', { name: 'Commit message for api' })).toHaveValue('');
    expect(api.getByRole('button', { name: /Commit$/ })).toBeDisabled();
    await userEvent.click(mobil.getByRole('button', { name: /Commit$/ }));
    await userEvent.click(mobil.getByRole('button', { name: /Push/ }));

    expect(stage).toHaveBeenCalledExactlyOnceWith('/ws/mobil', 'App.tsx');
    expect(commit).toHaveBeenCalledExactlyOnceWith('/ws/mobil', 'mobil: fix');
    expect(push).toHaveBeenCalledExactlyOnceWith('/ws/mobil');
  });

  it('a group can be collapsed and expanded from the keyboard', async () => {
    openTwoRepos();
    render(<GitPanel />);
    const header = screen.getByRole('button', { name: /^api/ });
    expect(header).toHaveAttribute('aria-expanded', 'true');

    header.focus();
    await userEvent.keyboard('{Enter}');

    expect(header).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('textbox', { name: 'Commit message for api' })).not.toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'Commit message for mobil' })).toBeInTheDocument();
  });

  it('a single folder looks as before: no group heading, the repository directly in the panel', () => {
    useWorkspaceStore.setState({ workspacePath: '/ws', refresh });
    useGitStore.setState({ repos: [makeRepo('ws', { rootId: '', rootPath: '/ws', changes: [makeChange('a.ts')] })] });

    render(<GitPanel />);

    expect(screen.queryByRole('region')).not.toBeInTheDocument();
    expect(screen.getByRole('combobox')).toHaveValue('main');
    expect(screen.getByText('a.ts')).toBeInTheDocument();
  });

  it('a single folder that is not a repository offers to initialise it', () => {
    useWorkspaceStore.setState({ workspacePath: '/ws', refresh });
    useGitStore.setState({ repos: [makeRepo('ws', { rootId: '', rootPath: '/ws', isRepo: false })] });

    render(<GitPanel />);

    expect(screen.getByText('Current folder is not a Git repository.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Initialize Git Repository/ })).toBeInTheDocument();
  });
});
