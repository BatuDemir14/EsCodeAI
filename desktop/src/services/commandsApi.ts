import type { SlashCommandList } from '../types/slashCommands';
import { requestJson } from './http';

/** Where to look for commands: a stored multi-root workspace by id, otherwise the open folder. */
export interface CommandsTarget {
  workspaceId?: string | null;
  workspacePath?: string | null;
}

export const commandsApi = {
  /** Built-in prompt commands plus the custom ones of the workspace and the user. Read fresh on every call. */
  list: (target: CommandsTarget) => {
    const params = new URLSearchParams();
    if (target.workspaceId) params.set('workspaceId', target.workspaceId);
    else if (target.workspacePath) params.set('workspacePath', target.workspacePath);
    const query = params.toString();
    return requestJson<SlashCommandList>(`/commands${query ? `?${query}` : ''}`);
  }
};
