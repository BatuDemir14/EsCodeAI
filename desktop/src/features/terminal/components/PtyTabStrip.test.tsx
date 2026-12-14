import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { makeWorkspace } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useChatStore } from '../../chat/store';
import { useWorkspaceStore } from '../../explorer/store';
import { terminalRuntime } from '../pty/runtime';
import { AGENT_TAB_ID, usePtyTabsStore } from '../ptyStore';
import { PtyTabStrip } from './PtyTabStrip';

const tabs = () => usePtyTabsStore.getState();
const tabNames = () => screen.getAllByRole('tab').map((t) => t.textContent);

function renderStrip() {
  const onActivate = vi.fn();
  render(<PtyTabStrip onActivate={onActivate} />);
  return onActivate;
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  useWorkspaceStore.setState({ workspacePath: '/ws' });
});

describe('PtyTabStrip', () => {
  it('always offers the read-only Agent tab', async () => {
    renderStrip();
    expect(tabNames()).toEqual(['Agent']);
    await userEvent.click(screen.getByRole('tab', { name: 'Agent' }));
    expect(tabs().activeTabId).toBe(AGENT_TAB_ID);
  });

  it('adds terminals and switches between them', async () => {
    const onActivate = renderStrip();
    const add = screen.getByRole('button', { name: 'Yeni Terminal Ekle (+)' });
    await userEvent.click(add);
    await userEvent.click(add);

    expect(tabNames()).toEqual(['terminal 1', 'terminal 2', 'Agent']);
    expect(screen.getByRole('tab', { name: 'terminal 2' })).toHaveAttribute('aria-selected', 'true');
    expect(tabs().tabs[0]).toMatchObject({ rootPath: '/ws' });

    await userEvent.click(screen.getByRole('tab', { name: 'terminal 1' }));
    expect(screen.getByRole('tab', { name: 'terminal 1' })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('tab', { name: 'terminal 2' })).toHaveAttribute('aria-selected', 'false');
    expect(onActivate).toHaveBeenCalled();
  });

  it('renames a tab by double click, and with F2 from the keyboard', async () => {
    tabs().addTab({ name: 'ws', path: '/ws' });
    renderStrip();

    await userEvent.dblClick(screen.getByRole('tab', { name: 'terminal 1' }));
    const input = screen.getByRole('textbox', { name: 'terminal 1 sekmesini yeniden adlandır' });
    await userEvent.clear(input);
    await userEvent.type(input, 'dev server{Enter}');
    expect(tabNames()).toEqual(['dev server', 'Agent']);

    screen.getByRole('tab', { name: 'dev server' }).focus();
    await userEvent.keyboard('{F2}');
    await userEvent.type(screen.getByRole('textbox'), 'x{Escape}');
    expect(tabNames()).toEqual(['dev server', 'Agent']);
  });

  it('closes a tab', async () => {
    tabs().addTab({ name: 'ws', path: '/ws' });
    tabs().addTab({ name: 'ws', path: '/ws' });
    renderStrip();

    await userEvent.click(screen.getByRole('button', { name: 'terminal 2 terminalini kapat' }));
    expect(tabNames()).toEqual(['terminal 1', 'Agent']);
    expect(screen.getByRole('tab', { name: 'terminal 1' })).toHaveAttribute('aria-selected', 'true');
  });

  it('opens a new terminal in the picked root of a multi-root workspace', async () => {
    const workspace = makeWorkspace(['api', 'mobil']);
    useWorkspaceStore.setState({ workspaceId: workspace.id, roots: workspace.roots, workspacePath: '/ws/api' });
    renderStrip();

    await userEvent.selectOptions(
      screen.getByRole('combobox', { name: 'Yeni terminalin açılacağı proje klasörü' }),
      'mobil'
    );
    await userEvent.click(screen.getByRole('button', { name: 'Yeni Terminal Ekle (+): mobil' }));

    expect(tabs().tabs[0]).toMatchObject({ rootPath: '/ws/mobil', rootName: 'mobil' });
    expect(screen.getAllByRole('tab')[0].textContent).toContain('mobil');
  });

  it('adds the last command output of the active terminal to the chat composer', async () => {
    const id = tabs().addTab({ name: 'ws', path: '/ws' })!;
    const unregister = terminalRuntime.register(id, {
      getSelection: () => '',
      getLastCommandOutput: () => '$ npm test\n2 failed',
      focus: () => {}
    });
    renderStrip();

    await userEvent.click(screen.getByRole('button', { name: 'Son komutun çıktısını sohbete ekle' }));

    expect(useChatStore.getState().externalPromptInsert).toContain('```terminal\n$ npm test\n2 failed\n```');
    unregister();
  });

  it('has nothing to add to the chat from the Agent tab', () => {
    renderStrip();
    expect(screen.getByRole('button', { name: 'Son komutun çıktısını sohbete ekle' })).toBeDisabled();
  });
});
