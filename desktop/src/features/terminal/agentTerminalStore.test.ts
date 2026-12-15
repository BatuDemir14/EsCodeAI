import { beforeEach, describe, expect, it } from 'vitest';
import { resetStores } from '../../test/resetStores';
import type { ToolExecutionRecord } from '../../types/api';
import { useAgentTerminalStore } from './agentTerminalStore';

const tool = (patch: Partial<ToolExecutionRecord>): ToolExecutionRecord => ({
  callId: 'c1',
  toolName: 'run_terminal',
  argumentsJson: JSON.stringify({ command: 'npm test' }),
  resultContent: '',
  allowed: true,
  success: false,
  durationMs: 0,
  ...patch
});
const entries = () => useAgentTerminalStore.getState().entries;
const record = (patch: Partial<ToolExecutionRecord>) => useAgentTerminalStore.getState().record(tool(patch));

beforeEach(resetStores);

describe('agent terminal log', () => {
  it('shows a running command, then its output without colour codes', () => {
    record({});
    expect(entries()).toEqual([{ callId: 'c1', command: 'npm test', output: '', status: 'running' }]);

    record({ resultContent: '\x1b[32mPASS\x1b[0m 3 tests', success: true, durationMs: 12 });
    expect(entries()).toEqual([{ callId: 'c1', command: 'npm test', output: 'PASS 3 tests', status: 'success' }]);
  });

  it('ignores every other tool', () => {
    record({ toolName: 'read_file' });
    record({ toolName: 'write_file' });
    expect(entries()).toEqual([]);
  });

  it('marks blocked and failed commands, and survives malformed arguments', () => {
    record({ callId: 'a', allowed: false });
    record({ callId: 'b', durationMs: 5, success: false, resultContent: 'exit 1' });
    record({ callId: 'c', argumentsJson: '{not json' });
    expect(entries().map((e) => [e.callId, e.status, e.command])).toEqual([
      ['a', 'blocked', 'npm test'],
      ['b', 'failed', 'npm test'],
      ['c', 'running', '']
    ]);
  });

  it('a late tool_start does not wipe a result that already arrived', () => {
    record({ resultContent: 'done', success: true, durationMs: 9 });
    record({});
    expect(entries()[0]).toMatchObject({ output: 'done', status: 'success' });
  });

  it('keeps the tail of long output and only the most recent commands', () => {
    record({ resultContent: `${'a'.repeat(30_000)}END`, success: true, durationMs: 1 });
    expect(entries()[0].output).toHaveLength(20_000);
    expect(entries()[0].output.endsWith('END')).toBe(true);

    for (let i = 0; i < 60; i++) record({ callId: `n${i}` });
    expect(entries()).toHaveLength(50);
    expect(entries()[49].callId).toBe('n59');
  });
});
