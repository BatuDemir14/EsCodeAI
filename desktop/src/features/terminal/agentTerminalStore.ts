import { create } from 'zustand';
import type { ToolExecutionRecord } from '../../types/api';
import { toolStatus } from '../chat/toolDescriptions';
import type { ToolStatus } from '../chat/toolDescriptions';
import { stripAnsi } from './ansi';

const MAX_ENTRIES = 50;
const MAX_OUTPUT_CHARS = 20_000;

/** One `run_terminal` call made by the agent (through the backend's approval flow), for display only. */
export interface AgentTerminalEntry {
  callId: string;
  command: string;
  output: string;
  status: ToolStatus;
}

interface AgentTerminalState {
  entries: AgentTerminalEntry[];
  /** Records a tool event of the chat stream; anything but `run_terminal` is ignored. */
  record: (tool: ToolExecutionRecord) => void;
  clear: () => void;
}

function commandOf(tool: ToolExecutionRecord): string {
  try {
    const args: unknown = JSON.parse(tool.argumentsJson || '{}');
    const command = (args as { command?: unknown }).command;
    return typeof command === 'string' ? command : '';
  } catch {
    return '';
  }
}

/**
 * Read-only log behind the "Agent" terminal tab. It only mirrors what the chat stream reports; it has no
 * connection to the user's shell sessions in either direction.
 */
export const useAgentTerminalStore = create<AgentTerminalState>((set) => ({
  entries: [],

  record: (tool) => {
    if (tool.toolName !== 'run_terminal') return;
    const entry: AgentTerminalEntry = {
      callId: tool.callId,
      command: commandOf(tool),
      output: stripAnsi(tool.resultContent ?? '').slice(-MAX_OUTPUT_CHARS),
      status: toolStatus(tool)
    };
    set((s) => {
      const index = s.entries.findIndex((e) => e.callId === entry.callId);
      if (index < 0) return { entries: [...s.entries, entry].slice(-MAX_ENTRIES) };
      // A late or duplicate `tool_start` must not wipe a result that already arrived.
      if (entry.status === 'running' && s.entries[index].status !== 'running') return s;
      const entries = [...s.entries];
      entries[index] = entry;
      return { entries };
    });
  },

  clear: () => set({ entries: [] })
}));
