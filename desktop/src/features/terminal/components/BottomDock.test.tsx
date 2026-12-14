import { act, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useLayoutStore } from '../../../app/layoutStore';
import { makeFakePtyBridge } from '../../../test/fakePtyBridge';
import { makeTool } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useWorkspaceStore } from '../../explorer/store';
import { useAgentTerminalStore } from '../agentTerminalStore';
import { usePtyTabsStore } from '../ptyStore';
import { BottomDock } from './BottomDock';

// The emulator itself is covered by XtermView.test.tsx; here it is a marker that mounts and unmounts.
const mounted = vi.hoisted(() => ({ events: [] as string[] }));
vi.mock('./XtermView', async () => {
  const React = await import('react');
  const FakeXtermView = ({ tabId, cwd }: { tabId: string; cwd: string }) => {
    React.useEffect(() => {
      mounted.events.push(`open ${tabId} ${cwd}`);
      return () => void mounted.events.push(`close ${tabId}`);
    }, [tabId, cwd]);
    return <div data-testid={`xterm-${tabId}`} />;
  };
  return { default: FakeXtermView };
});

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  mounted.events = [];
  useWorkspaceStore.setState({ workspacePath: '/ws' });
  useLayoutStore.setState({ showBottomDock: true });
  return () => {
    delete window.escodeDesktop;
  };
});

describe('BottomDock terminal mode', () => {
  it('keeps the single-command terminal in a plain browser (no Electron bridge)', () => {
    render(<BottomDock />);
    expect(screen.getByRole('button', { name: 'Run' })).toBeInTheDocument();
    expect(screen.queryByRole('tablist')).toBeNull();
    expect(mounted.events).toEqual([]);
  });

  it('keeps the single-command terminal when node-pty is not available in Electron', async () => {
    const fake = makeFakePtyBridge({ available: false });
    fake.install();
    render(<BottomDock />);

    expect(await screen.findByRole('button', { name: 'Run' })).toBeInTheDocument();
    expect(fake.bridge.create).not.toHaveBeenCalled();
    expect(usePtyTabsStore.getState().tabs).toEqual([]);
  });

  it('opens an interactive terminal in the workspace folder when the bridge is available', async () => {
    makeFakePtyBridge().install();
    render(<BottomDock />);

    expect(await screen.findByTestId('xterm-pty-1')).toBeInTheDocument();
    expect(mounted.events).toEqual(['open pty-1 /ws']);
    expect(screen.getByRole('tab', { name: 'terminal 1' })).toHaveAttribute('aria-selected', 'true');
    expect(screen.queryByRole('button', { name: 'Run' })).toBeNull();
  });

  it('keeps every shell alive while another tab, another dock view or the collapsed dock is shown', async () => {
    makeFakePtyBridge().install();
    render(<BottomDock />);
    await screen.findByTestId('xterm-pty-1');

    await userEvent.click(screen.getByRole('button', { name: 'Yeni Terminal Ekle (+)' }));
    await screen.findByTestId('xterm-pty-2');
    await userEvent.click(screen.getByRole('button', { name: /Pending Review/ }));
    act(() => useLayoutStore.getState().toggleBottomDock());
    act(() => useLayoutStore.getState().toggleBottomDock());

    expect(mounted.events).toEqual(['open pty-1 /ws', 'open pty-2 /ws']);
  });

  it('ends only the shell of the tab that is closed', async () => {
    makeFakePtyBridge().install();
    render(<BottomDock />);
    await screen.findByTestId('xterm-pty-1');
    await userEvent.click(screen.getByRole('button', { name: 'Yeni Terminal Ekle (+)' }));
    await screen.findByTestId('xterm-pty-2');

    await userEvent.click(screen.getByRole('button', { name: 'terminal 1 terminalini kapat' }));

    await waitFor(() => expect(mounted.events).toEqual(['open pty-1 /ws', 'open pty-2 /ws', 'close pty-1']));
  });

  it('shows agent commands read-only in the Agent tab, apart from the user terminals', async () => {
    const fake = makeFakePtyBridge();
    fake.install();
    render(<BottomDock />);
    await screen.findByTestId('xterm-pty-1');
    act(() =>
      useAgentTerminalStore.getState().record(
        makeTool({
          toolName: 'run_terminal',
          argumentsJson: '{"command":"dotnet build"}',
          resultContent: 'Build succeeded <b>x</b>',
          durationMs: 5
        })
      )
    );

    await userEvent.click(screen.getByRole('tab', { name: 'Agent' }));

    const panel = screen.getByRole('tabpanel', { name: 'Agent' });
    expect(panel.textContent).toContain('dotnet build');
    expect(panel.textContent).toContain('Build succeeded <b>x</b>');
    expect(panel.querySelector('b, input, textarea')).toBeNull();
    // Agent output never reaches a user shell.
    expect(fake.bridge.write).not.toHaveBeenCalled();
  });
});
