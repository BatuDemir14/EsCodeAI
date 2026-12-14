import { describe, expect, it } from 'vitest';
import type { ChatMessage } from '../../types/api';
import { formatCostUsd, formatTokenCount, summarizeSessionUsage } from './sessionUsage';

function assistant(overrides: Partial<ChatMessage>): ChatMessage {
  return {
    id: 'm',
    sessionId: 's',
    role: 'assistant',
    content: '',
    modeId: 'agent',
    toolCalls: [],
    contextReferences: [],
    promptTokens: 0,
    completionTokens: 0,
    createdAtUtc: '2026-01-01T00:00:00Z',
    ...overrides
  };
}

describe('summarizeSessionUsage', () => {
  it('adds up the priced assistant turns of the session', () => {
    const usage = summarizeSessionUsage(
      [
        assistant({ role: 'user', promptTokens: 999, completionTokens: 999, estimatedCostUsd: 9 }),
        assistant({ promptTokens: 1000, completionTokens: 200, cacheCreationTokens: 800, estimatedCostUsd: 0.01 }),
        assistant({ promptTokens: 1200, completionTokens: 100, cacheReadTokens: 800, estimatedCostUsd: 0.002 })
      ],
      null
    );

    expect(usage).toMatchObject({
      promptTokens: 2200,
      completionTokens: 300,
      cacheReadTokens: 800,
      cacheCreationTokens: 800,
      unpricedTurns: 0
    });
    expect(usage.costUsd).toBeCloseTo(0.012, 6);
  });

  it('counts the summary calls of the session: each summary message carries its own usage', () => {
    const usage = summarizeSessionUsage(
      [
        assistant({ promptTokens: 1000, completionTokens: 100, estimatedCostUsd: 0.01 }),
        assistant({ role: 'summary', promptTokens: 900, completionTokens: 120, estimatedCostUsd: 0.0015 })
      ],
      null
    );

    expect(usage).toMatchObject({ promptTokens: 1900, completionTokens: 220, unpricedTurns: 0 });
    expect(usage.costUsd).toBeCloseTo(0.0115, 6);
  });

  it('has no cost when no turn has a price: only tokens are known', () => {
    const usage = summarizeSessionUsage(
      [assistant({ promptTokens: 500, completionTokens: 50 }), assistant({ promptTokens: 10, estimatedCostUsd: null })],
      null
    );

    expect(usage.costUsd).toBeNull();
    expect(usage.unpricedTurns).toBe(2);
    expect(usage.promptTokens + usage.completionTokens).toBe(560);
  });

  it('counts turns without a price separately instead of inventing a cost for them', () => {
    const usage = summarizeSessionUsage(
      [assistant({ promptTokens: 100, estimatedCostUsd: 0.5 }), assistant({ promptTokens: 100 })],
      null
    );

    expect(usage.costUsd).toBe(0.5);
    expect(usage.unpricedTurns).toBe(1);
  });

  it('includes the turn that is not saved yet and ignores turns without tokens', () => {
    const usage = summarizeSessionUsage([assistant({ promptTokens: 0, completionTokens: 0 })], {
      promptTokens: 40,
      completionTokens: 10,
      cacheReadTokens: 30,
      cacheCreationTokens: 0,
      estimatedCostUsd: 0.25
    });

    expect(usage).toEqual({
      promptTokens: 40,
      completionTokens: 10,
      cacheReadTokens: 30,
      cacheCreationTokens: 0,
      costUsd: 0.25,
      unpricedTurns: 0
    });
  });
});

describe('formatting', () => {
  it('always marks a cost as an estimate', () => {
    expect(formatCostUsd(0.00123)).toBe('≈ $0.0012');
    expect(formatCostUsd(1.239)).toBe('≈ $1.24');
  });

  it('shortens large token counts', () => {
    expect(formatTokenCount(950)).toBe('950');
    expect(formatTokenCount(12_345)).toBe('12.3k');
    expect(formatTokenCount(2_500_000)).toBe('2.5M');
  });
});
