import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { useToastStore } from '../../../shared/stores/toastStore';
import { makeChange, makeRepo, makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useWorkspaceStore } from '../../explorer/store';
import { blockingFiles, defaultStashName, isBlockedByLocalChanges, useBranchSwitchStore } from '../branchSwitch';
import { useGitStore } from '../store';
import { GitPanel } from './GitPanel';

const GIT_REFUSAL =
  'error: Your local changes to the following files would be overwritten by checkout:\n' +
  '\tsrc/a.cs\n\tsrc/b.cs\n' +
  'Please commit your changes or stash them before you switch branches.\nAborting';

let refresh: ReturnType<typeof vi.fn>;

function openRepo() {
  const workspace = makeWorkspace(['api']);
  useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api', refresh });
  useGitStore.setState({
    repos: [makeRepo('api', { branch: 'test', branches: ['test', 'main'], changes: [makeChange('src/a.cs')] })]
  });
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  refresh = vi.fn().mockResolvedValue(undefined);
});

describe('branch switch blocked by local changes', () => {
  it('recognises git’s refusal and the files it names', () => {
    expect(isBlockedByLocalChanges(GIT_REFUSAL)).toBe(true);
    expect(isBlockedByLocalChanges("error: pathspec 'x' did not match any file(s) known to git")).toBe(false);
    expect(blockingFiles(GIT_REFUSAL)).toEqual(['src/a.cs', 'src/b.cs']);
    expect(defaultStashName('test', 'main', new Date(2026, 11, 15, 9, 5))).toBe(
      'test → main öncesi (2026-12-15 09:05)'
    );
  });

  it('offers to stash; accepting stashes under the typed name and then switches', async () => {
    openRepo();
    const checkout = vi
      .spyOn(apiClient, 'gitCheckout')
      .mockRejectedValueOnce(new Error(GIT_REFUSAL))
      .mockResolvedValueOnce({ success: true, output: "Switched to branch 'main'" });
    const stash = vi.spyOn(apiClient, 'gitStash').mockResolvedValue({ success: true, output: 'Saved' });
    render(<GitPanel />);

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Branch of api' }), 'main');

    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('src/a.cs')).toBeInTheDocument();
    expect(stash).not.toHaveBeenCalled();
    const name = within(dialog).getByRole('textbox', { name: 'Stash adı' });
    await userEvent.clear(name);
    await userEvent.type(name, 'yarım iş');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Stash’le ve geç' }));

    expect(stash).toHaveBeenCalledWith('/ws/api', 'yarım iş');
    expect(checkout).toHaveBeenLastCalledWith('/ws/api', 'main', false);
    expect(stash.mock.invocationCallOrder[0]).toBeLessThan(checkout.mock.invocationCallOrder[1]);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(useToastStore.getState().message).toContain('yarım iş');
  });

  it('declining changes nothing', async () => {
    openRepo();
    const checkout = vi.spyOn(apiClient, 'gitCheckout').mockRejectedValueOnce(new Error(GIT_REFUSAL));
    const stash = vi.spyOn(apiClient, 'gitStash');
    render(<GitPanel />);

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Branch of api' }), 'main');
    await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Vazgeç' }));

    expect(stash).not.toHaveBeenCalled();
    expect(checkout).toHaveBeenCalledTimes(1);
    expect(useBranchSwitchStore.getState().blocked).toBeNull();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Branch of api' })).toHaveValue('test');
  });

  it('other checkout errors are shown as a toast, without the dialog', async () => {
    openRepo();
    vi.spyOn(apiClient, 'gitCheckout').mockRejectedValueOnce(new Error('fatal: invalid reference: main'));
    render(<GitPanel />);

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Branch of api' }), 'main');

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(useToastStore.getState().message).toBe('Branch hatası: fatal: invalid reference: main');
  });

  it('a failed stash does not switch', async () => {
    openRepo();
    const checkout = vi.spyOn(apiClient, 'gitCheckout').mockRejectedValueOnce(new Error(GIT_REFUSAL));
    vi.spyOn(apiClient, 'gitStash').mockRejectedValue(new Error('fatal: stash failed'));
    render(<GitPanel />);

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Branch of api' }), 'main');
    await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Stash’le ve geç' }));

    expect(checkout).toHaveBeenCalledTimes(1);
    expect(useToastStore.getState().message).toBe('Stash hatası: fatal: stash failed');
  });
});
