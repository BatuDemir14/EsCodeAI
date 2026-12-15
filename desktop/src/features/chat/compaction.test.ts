import { describe, expect, it } from 'vitest';
import type { ChatCompactionResult, ChatMessage } from '../../types/api';
import { applyCompaction, contextPercent, contextUsageOf } from './compaction';

function msg(id: string, role: ChatMessage['role'], overrides: Partial<ChatMessage> = {}): ChatMessage {
  return { id, role, content: id, createdAtUtc: '2026-01-01T00:00:00Z', ...overrides } as ChatMessage;
}

const summary = msg('sum', 'summary', { compactedMessageCount: 2 });
const compacted: ChatCompactionResult = { status: 'Compacted', summary, compactedMessageIds: ['m0', 'm1'] };

describe('applyCompaction', () => {
  it('flags the replaced messages, keeps them, and puts the summary right after them', () => {
    const before = [msg('m0', 'user'), msg('m1', 'assistant'), msg('m2', 'user'), msg('m3', 'assistant')];

    const after = applyCompaction(before, compacted);

    expect(after.map((m) => m.id)).toEqual(['m0', 'm1', 'sum', 'm2', 'm3']);
    expect(after.map((m) => Boolean(m.isCompacted))).toEqual([true, true, false, false, false]);
    expect(after[0].content).toBe('m0');
    expect(before[0].isCompacted).toBeUndefined();
  });

  it('is a no-op when the same result is applied twice', () => {
    const once = applyCompaction([msg('m0', 'user'), msg('m1', 'assistant'), msg('m2', 'user')], compacted);

    expect(applyCompaction(once, compacted).map((m) => m.id)).toEqual(['m0', 'm1', 'sum', 'm2']);
  });

  it('places a newer summary after the block it replaced, including the summary it absorbed', () => {
    const before = [
      msg('m0', 'user', { isCompacted: true }),
      msg('old', 'summary'),
      msg('m1', 'user'),
      msg('m2', 'assistant'),
      msg('m3', 'user')
    ];

    const after = applyCompaction(before, { status: 'Compacted', summary, compactedMessageIds: ['m1', 'm2', 'old'] });

    expect(after.map((m) => m.id)).toEqual(['m0', 'old', 'm1', 'm2', 'sum', 'm3']);
    expect(after.find((m) => m.id === 'old')?.isCompacted).toBe(true);
  });

  it('changes nothing for a result that did not compact', () => {
    const before = [msg('m0', 'user')];

    expect(applyCompaction(before, { status: 'Failed', message: 'x' })).toEqual(before);
  });
});

describe('contextUsageOf', () => {
  it('prefers the live value', () => {
    const stored = [msg('a', 'assistant', { contextUsedTokens: 10, contextLimitTokens: 100 })];

    expect(contextUsageOf(stored, { usedTokens: 50, limitTokens: 200 })).toEqual({ usedTokens: 50, limitTokens: 200 });
  });

  it('falls back to the last assistant turn that recorded a size', () => {
    const stored = [
      msg('a1', 'assistant', { contextUsedTokens: 10, contextLimitTokens: 100, createdAtUtc: '2026-01-01T00:00:00Z' }),
      msg('u', 'user', { createdAtUtc: '2026-01-01T00:01:00Z' }),
      msg('a2', 'assistant', { contextUsedTokens: 40, contextLimitTokens: 100, createdAtUtc: '2026-01-01T00:02:00Z' })
    ];

    expect(contextUsageOf(stored, null)).toEqual({ usedTokens: 40, limitTokens: 100 });
  });

  it('uses a manual summary made after the last turn, even though it sits earlier in the list', () => {
    const stored = [
      msg('sum', 'summary', {
        contextUsedTokens: 15,
        contextLimitTokens: 100,
        createdAtUtc: '2026-01-01T00:00:30Z',
        compactedAtUtc: '2026-01-01T00:05:00Z'
      }),
      msg('a2', 'assistant', { contextUsedTokens: 90, contextLimitTokens: 100, createdAtUtc: '2026-01-01T00:02:00Z' })
    ];

    expect(contextUsageOf(stored, null)).toEqual({ usedTokens: 15, limitTokens: 100 });
  });

  it('is null when nothing was measured', () => {
    expect(contextUsageOf([msg('u', 'user'), msg('a', 'assistant')], null)).toBeNull();
  });
});

describe('contextPercent', () => {
  it('rounds and caps at 100', () => {
    expect(contextPercent({ usedTokens: 4321, limitTokens: 10000 })).toBe(43);
    expect(contextPercent({ usedTokens: 12000, limitTokens: 10000 })).toBe(100);
    expect(contextPercent({ usedTokens: 5, limitTokens: 0 })).toBe(0);
  });
});
