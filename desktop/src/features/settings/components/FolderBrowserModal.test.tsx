import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { resetStores } from '../../../test/resetStores';
import { useWorkspaceStore } from '../../explorer/store';
import { FolderBrowserModal } from './FolderBrowserModal';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  vi.spyOn(apiClient, 'browseFolders').mockResolvedValue({
    currentPath: '/projects',
    parentPath: '/',
    directories: [{ name: 'mobil', fullPath: '/projects/mobil' }],
    drives: []
  });
});

describe('FolderBrowserModal', () => {
  it('in "add" mode adds the picked folder to the open workspace instead of replacing it', async () => {
    const addFolder = vi.fn().mockResolvedValue(undefined);
    const switchWorkspace = vi.fn().mockResolvedValue(undefined);
    useWorkspaceStore.setState({ workspacePath: '/projects/api', folderPickerMode: 'add', addFolder, switchWorkspace });
    render(<FolderBrowserModal />);

    expect(screen.getByRole('dialog', { name: "Workspace'e Klasör Ekle" })).toBeInTheDocument();
    await userEvent.dblClick(await screen.findByText('mobil'));

    expect(addFolder).toHaveBeenCalledExactlyOnceWith('/projects/mobil');
    expect(switchWorkspace).not.toHaveBeenCalled();
  });

  it('in "open" mode opens the picked folder as the workspace', async () => {
    const addFolder = vi.fn();
    const switchWorkspace = vi.fn().mockResolvedValue(undefined);
    useWorkspaceStore.setState({
      workspacePath: '/projects/api',
      folderPickerMode: 'open',
      addFolder,
      switchWorkspace
    });
    render(<FolderBrowserModal />);

    expect(screen.getByRole('dialog', { name: 'Select Workspace Folder' })).toBeInTheDocument();
    await userEvent.click(await screen.findByRole('button', { name: 'Open Workspace' }));

    expect(switchWorkspace).toHaveBeenCalledExactlyOnceWith('/projects');
    expect(addFolder).not.toHaveBeenCalled();
  });
});
