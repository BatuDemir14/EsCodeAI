import { create } from 'zustand';
import { commandsApi, type CommandsTarget } from '../../../services/commandsApi';
import type { SlashCommandDto, SlashCommandProblem } from '../../../types/slashCommands';

export interface SlashCommandsState {
  /** Prompt commands of the open workspace (built-in /review, /init and custom files); empty until loaded. */
  promptCommands: SlashCommandDto[];
  problems: SlashCommandProblem[];
  /** Reloads the list; the backend reads the command files on every call, so edits show up at once. */
  load: (target: CommandsTarget) => Promise<void>;
}

let latestRequest = 0;

export const useSlashCommandsStore = create<SlashCommandsState>((set) => ({
  promptCommands: [],
  problems: [],
  load: async (target) => {
    const request = ++latestRequest;
    try {
      const result = await commandsApi.list(target);
      // A slower answer for a workspace that is no longer open must not overwrite the newer one.
      if (request !== latestRequest) return;
      set({ promptCommands: result.commands, problems: result.problems });
    } catch {
      // Backend not reachable yet: the app commands still work; the next load tries again.
    }
  }
}));
