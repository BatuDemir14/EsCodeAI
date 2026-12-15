import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useWorkspaceStore } from '../../explorer/store';
import { selectActiveTerminal, useTerminalStore } from '../store';
import { DockTabs } from './DockTabs';

const renderDock = () =>
  render(
    <DockTabs dockTab="terminal" setDockTab={() => {}} selectedTerminalText="" setSelectedTerminalText={() => {}} />
  );

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('DockTabs', () => {
  it('lets the user pick the root a new terminal opens in, and commands run in that folder', async () => {
    const workspace = makeWorkspace(['api', 'mobil']);
    useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api' });
    const stream = vi.spyOn(apiClient, 'streamTerminal').mockResolvedValue(undefined);
    renderDock();

    await userEvent.selectOptions(
      screen.getByRole('combobox', { name: 'Yeni terminalin açılacağı proje klasörü' }),
      'mobil'
    );
    await userEvent.click(screen.getByRole('button', { name: 'Yeni Terminal Ekle (+): mobil' }));

    const term = selectActiveTerminal(useTerminalStore.getState());
    expect(term).toMatchObject({ rootPath: '/ws/mobil', rootName: 'mobil' });
    expect(term.name).toMatch(/ 2 · mobil$/);

    await useTerminalStore.getState().runCommand('npm test');
    expect(stream.mock.calls[0].slice(0, 2)).toEqual(['/ws/mobil', 'npm test']);

    // The first terminal still runs in the first root.
    useTerminalStore.getState().setActiveTerm('term-1');
    await useTerminalStore.getState().runCommand('dotnet build');
    expect(stream.mock.calls[1].slice(0, 2)).toEqual(['/ws/api', 'dotnet build']);
  });

  it('a single folder has no root picker', async () => {
    useWorkspaceStore.setState({ workspacePath: '/ws' });
    renderDock();

    expect(screen.queryByRole('combobox')).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Yeni Terminal Ekle (+)' }));

    expect(selectActiveTerminal(useTerminalStore.getState()).rootPath).toBeUndefined();
  });
});
