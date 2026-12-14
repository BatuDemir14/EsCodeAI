import { describe, expect, it } from 'vitest';
import type { HookRunInfo } from '../../types/hooks';
import { formatHookDuration, hookCommandLine, hookRunSummary } from './hookLabels';

const run = (overrides: Partial<HookRunInfo> = {}): HookRunInfo => ({
  event: 'PreToolUse',
  source: 'user',
  name: 'node guard.js',
  hookKey: 'k1',
  toolName: 'write_file',
  outcome: 'blocked',
  exitCode: 2,
  durationMs: 120,
  message: 'generated/ is read-only',
  finishedAtUtc: '2026-12-14T10:00:00Z',
  ...overrides
});

describe('hookLabels', () => {
  it('summarises a run on one line with event, tool, command, outcome and duration', () => {
    expect(hookRunSummary(run())).toBe('Hook · Araç öncesi · write_file · node guard.js — engelledi (120 ms)');
    expect(hookRunSummary(run({ event: 'Stop', toolName: null, outcome: 'timeout', durationMs: 30000 }))).toBe(
      'Hook · Tur bitince · node guard.js — zaman aşımı (30,0 sn)'
    );
  });

  it('formats durations', () => {
    expect(formatHookDuration(0)).toBe('0 ms');
    expect(formatHookDuration(999)).toBe('999 ms');
    expect(formatHookDuration(1250)).toBe('1,3 sn');
  });

  it('quotes arguments with spaces in the command line', () => {
    expect(hookCommandLine({ command: 'node', args: ['a b.js', '--x', ''] })).toBe('node "a b.js" --x ""');
    expect(hookCommandLine({ command: 'npx prettier --write', args: null })).toBe('npx prettier --write');
  });
});
