import type { TerminalCommandResult } from '../types/api';
import { BASE_URL, requestJson } from './http';
import { readSseStream } from './sse';

export interface TerminalStreamChunk {
  type: 'stdout' | 'stderr' | 'exit';
  text: string;
  exitCode?: number;
}

export const terminalApi = {
  runTerminal: (workspacePath: string, command: string) =>
    requestJson<TerminalCommandResult>('/terminal/run', {
      method: 'POST',
      body: JSON.stringify({ workspacePath, command })
    }),
  async streamTerminal(
    workspacePath: string,
    command: string,
    onChunk: (evt: TerminalStreamChunk) => void,
    signal?: AbortSignal
  ): Promise<void> {
    const res = await fetch(`${BASE_URL}/terminal/stream`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ workspacePath, command }),
      signal
    });
    if (!res.ok || !res.body) {
      throw new Error(`Terminal stream failed (${res.status})`);
    }
    await readSseStream<TerminalStreamChunk>(res.body, onChunk);
  },
  resolveTerminalApproval: (approvalId: string, decision: 'approve' | 'allow_always' | 'reject') =>
    requestJson<{ resolved: boolean; decision: string }>(`/terminal/approvals/${encodeURIComponent(approvalId)}`, {
      method: 'POST',
      body: JSON.stringify({ decision })
    })
};
