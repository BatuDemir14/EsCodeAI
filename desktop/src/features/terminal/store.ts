import { create } from 'zustand';
import { apiClient } from '../../services/apiClient';
import { errorMessage, isAbortError } from '../../shared/helpers/errors';
import { terminalLabels } from '../../shared/helpers/platform';
import { readJson, writeJson } from '../../shared/helpers/storage';
import { useWorkspaceStore } from '../explorer/store';

export const TERMINAL_HISTORY_STORAGE_KEY = 'escode.terminal.history.v1';
const MAX_HISTORY = 100;
const ANSI_ESCAPE_PATTERN = new RegExp(`${String.fromCharCode(27)}\\[[0-9;]*[a-zA-Z]`, 'g');

export interface TerminalInstance {
  id: string;
  name: string;
  output: string;
  running: boolean;
  abortCtrl?: AbortController;
  /** Folder the terminal runs in (a workspace root). Unset: the first root of the open workspace. */
  rootPath?: string;
  rootName?: string;
}

/** Removes ANSI colour / cursor escape sequences from terminal output. */
export function stripAnsi(chunk: string): string {
  return chunk.replace(ANSI_ESCAPE_PATTERN, '');
}

/** Appends a command to the history, skipping an immediate repeat and capping the length. */
export function pushCommandHistory(history: string[], cmd: string): string[] {
  return history[history.length - 1] === cmd ? history : [...history, cmd].slice(-MAX_HISTORY);
}

function loadHistory(): string[] {
  const saved = readJson<unknown>(TERMINAL_HISTORY_STORAGE_KEY, []);
  return Array.isArray(saved) ? (saved as string[]) : [];
}

export interface TerminalState {
  instances: TerminalInstance[];
  activeTermId: string;
  cmdHistory: string[];

  setActiveTerm: (id: string) => void;
  appendOutput: (termId: string, chunk: string) => void;
  /** Runs a command in the active terminal, streaming its output. `cls` / `clear` wipe the buffer. */
  runCommand: (rawCommand: string) => Promise<void>;
  stopActive: () => void;
  /** Opens another terminal, optionally bound to one workspace root. */
  addTerminal: (root?: { name: string; path: string }) => void;
  closeTerminal: (id: string) => void;
}

const patchInstance = (list: TerminalInstance[], id: string, patch: (t: TerminalInstance) => TerminalInstance) =>
  list.map((t) => (t.id === id ? patch(t) : t));

export function selectActiveTerminal(s: Pick<TerminalState, 'instances' | 'activeTermId'>): TerminalInstance {
  return s.instances.find((t) => t.id === s.activeTermId) ?? s.instances[0];
}

export const useTerminalStore = create<TerminalState>((set, get) => ({
  instances: [{ id: 'term-1', name: `${terminalLabels().instanceName} 1`, output: '', running: false }],
  activeTermId: 'term-1',
  cmdHistory: loadHistory(),

  setActiveTerm: (activeTermId) => set({ activeTermId }),

  appendOutput: (termId, chunk) => {
    const clean = stripAnsi(chunk);
    set((s) => ({ instances: patchInstance(s.instances, termId, (t) => ({ ...t, output: t.output + clean })) }));
  },

  runCommand: async (rawCommand) => {
    const cmd = rawCommand.trim();
    const activeTerm = selectActiveTerminal(get());
    if (!cmd || !activeTerm || activeTerm.running) return;

    const termId = activeTerm.id;
    const cmdHistory = pushCommandHistory(get().cmdHistory, cmd);
    writeJson(TERMINAL_HISTORY_STORAGE_KEY, cmdHistory);
    set({ cmdHistory });

    if (cmd.toLowerCase() === 'cls' || cmd.toLowerCase() === 'clear') {
      set((s) => ({ instances: patchInstance(s.instances, termId, (t) => ({ ...t, output: '' })) }));
      return;
    }

    const workspacePath = activeTerm.rootPath ?? useWorkspaceStore.getState().workspacePath;
    const ctrl = new AbortController();
    set((s) => ({
      instances: patchInstance(s.instances, termId, (t) => ({
        ...t,
        running: true,
        abortCtrl: ctrl,
        output: t.output + terminalLabels().promptLine(workspacePath || '.', cmd)
      }))
    }));

    try {
      await apiClient.streamTerminal(
        workspacePath,
        cmd,
        (evt) => {
          if (evt.text) get().appendOutput(termId, evt.text);
          if (evt.type === 'exit' && evt.exitCode !== undefined && evt.exitCode !== 0) {
            get().appendOutput(termId, `[Exit ${evt.exitCode}]\n`);
          }
        },
        ctrl.signal
      );
    } catch (err: unknown) {
      if (!isAbortError(err)) {
        get().appendOutput(termId, `Error: ${errorMessage(err)}\n`);
      }
    } finally {
      set((s) => ({
        instances: patchInstance(s.instances, termId, (t) => ({ ...t, running: false, abortCtrl: undefined }))
      }));
    }
  },

  stopActive: () => {
    const activeTerm = selectActiveTerminal(get());
    if (!activeTerm) return;
    activeTerm.abortCtrl?.abort();
    get().appendOutput(activeTerm.id, '\n^C [Durduruldu]\n');
    set((s) => ({
      instances: patchInstance(s.instances, activeTerm.id, (t) => ({ ...t, running: false, abortCtrl: undefined }))
    }));
  },

  addTerminal: (root) => {
    const nextNum = get().instances.length + 1;
    const newTerm: TerminalInstance = {
      id: `term-${Date.now()}`,
      name: `${terminalLabels().instanceName} ${nextNum}${root ? ` · ${root.name}` : ''}`,
      output: '',
      running: false,
      rootPath: root?.path,
      rootName: root?.name
    };
    set((s) => ({ instances: [...s.instances, newTerm], activeTermId: newTerm.id }));
  },

  closeTerminal: (id) => {
    const { instances, activeTermId } = get();
    instances.find((t) => t.id === id)?.abortCtrl?.abort();
    if (instances.length <= 1) return;
    const remaining = instances.filter((t) => t.id !== id);
    set({
      instances: remaining,
      activeTermId: activeTermId === id && remaining.length > 0 ? remaining[remaining.length - 1].id : activeTermId
    });
  }
}));
