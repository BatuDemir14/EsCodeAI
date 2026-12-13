import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../services/apiClient';
import { resetStores } from '../../test/resetStores';
import { useWorkspaceStore } from '../explorer/store';
import {
  pushCommandHistory,
  selectActiveTerminal,
  stripAnsi,
  TERMINAL_HISTORY_STORAGE_KEY,
  useTerminalStore
} from './store';

// The terminal wording follows the host OS; pin it so the assertions hold on every CI runner.
const host = vi.hoisted(() => ({ platform: 'windows' as 'windows' | 'mac' | 'linux' }));
vi.mock('../../shared/helpers/platform', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../../shared/helpers/platform')>();
  return { ...actual, terminalLabels: () => actual.terminalLabels(host.platform) };
});

const active = () => selectActiveTerminal(useTerminalStore.getState());

beforeEach(() => {
  vi.restoreAllMocks();
  host.platform = 'windows';
  resetStores();
  useWorkspaceStore.setState({ workspacePath: '/ws' });
});

describe('terminal helpers', () => {
  it('stripAnsi removes colour escape sequences', () => {
    expect(stripAnsi('\u001b[31mred\u001b[0m plain')).toBe('red plain');
  });

  it('pushCommandHistory skips an immediate repeat and caps the history at 100', () => {
    expect(pushCommandHistory(['ls'], 'ls')).toEqual(['ls']);
    const long = Array.from({ length: 100 }, (_, i) => `cmd${i}`);
    const next = pushCommandHistory(long, 'new');
    expect(next).toHaveLength(100);
    expect(next[99]).toBe('new');
    expect(next[0]).toBe('cmd1');
  });
});

describe('terminalStore', () => {
  it('runCommand streams output into the active terminal and records history', async () => {
    const stream = vi.spyOn(apiClient, 'streamTerminal').mockImplementation(async (_ws, _cmd, onChunk) => {
      expect(active().running).toBe(true);
      onChunk({ type: 'stdout', text: '\u001b[32mok\u001b[0m\n' });
      onChunk({ type: 'exit', text: '', exitCode: 2 });
    });

    await useTerminalStore.getState().runCommand('  npm test  ');

    expect(stream.mock.calls[0].slice(0, 2)).toEqual(['/ws', 'npm test']);
    expect(active()).toMatchObject({ running: false, output: 'PS /ws> npm test\nok\n[Exit 2]\n' });
    expect(useTerminalStore.getState().cmdHistory).toEqual(['npm test']);
    expect(JSON.parse(localStorage.getItem(TERMINAL_HISTORY_STORAGE_KEY) ?? '[]')).toEqual(['npm test']);
  });

  it('runCommand writes a failure into the terminal output', async () => {
    vi.spyOn(apiClient, 'streamTerminal').mockRejectedValue(new Error('backend offline'));

    await useTerminalStore.getState().runCommand('ls');

    expect(active().output).toContain('Error: backend offline');
    expect(active().running).toBe(false);
  });

  it('cls clears the buffer without calling the backend', async () => {
    const stream = vi.spyOn(apiClient, 'streamTerminal');
    useTerminalStore.getState().appendOutput('term-1', 'old output');

    await useTerminalStore.getState().runCommand('cls');

    expect(active().output).toBe('');
    expect(stream).not.toHaveBeenCalled();
  });

  it('addTerminal activates the new terminal and closeTerminal never removes the last one', () => {
    useTerminalStore.getState().addTerminal();
    const [first, second] = useTerminalStore.getState().instances;
    expect(second.name).toBe('powershell 2');
    expect(useTerminalStore.getState().activeTermId).toBe(second.id);

    useTerminalStore.getState().closeTerminal(second.id);
    expect(useTerminalStore.getState()).toMatchObject({ instances: [first], activeTermId: first.id });

    useTerminalStore.getState().closeTerminal(first.id);
    expect(useTerminalStore.getState().instances).toHaveLength(1);
  });

  it('uses the generic shell wording instead of PowerShell on macOS', async () => {
    host.platform = 'mac';
    vi.spyOn(apiClient, 'streamTerminal').mockResolvedValue(undefined);

    await useTerminalStore.getState().runCommand('ls');
    useTerminalStore.getState().addTerminal();

    const [first, second] = useTerminalStore.getState().instances;
    expect(first.output).toBe('/ws $ ls\n');
    expect(second.name).toBe('terminal 2');
  });

  it('stopActive aborts the running command and marks the terminal idle', () => {
    const ctrl = new AbortController();
    useTerminalStore.setState({
      instances: [{ id: 'term-1', name: 'powershell 1', output: '', running: true, abortCtrl: ctrl }]
    });

    useTerminalStore.getState().stopActive();

    expect(ctrl.signal.aborted).toBe(true);
    expect(active()).toMatchObject({ running: false, output: '\n^C [Durduruldu]\n' });
  });
});
