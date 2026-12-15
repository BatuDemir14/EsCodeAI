import type { ContextBreakdown, TurnTraceRecord } from '../types/traces';

/** A two-call turn: a retry, two tool calls (one refused by the mode) and a checkpoint. Test data only. */
export function makeContext(overrides: Partial<ContextBreakdown> = {}): ContextBreakdown {
  return {
    components: [
      { key: 'system_prompt', tokens: 600, cacheable: true },
      { key: 'tool_definitions', tokens: 200, cacheable: true },
      { key: 'history', tokens: 100, cacheable: true },
      { key: 'current_message', tokens: 100, cacheable: false }
    ],
    totalTokens: 1000,
    estimatedTokens: 980,
    reportedTokens: 1000,
    contextLimitTokens: 10000,
    hashes: { system_stable: 'abc123def456' },
    cacheableTokens: 900,
    perTurnTokens: 100,
    ...overrides
  };
}

export function makeTrace(overrides: Partial<TurnTraceRecord> = {}): TurnTraceRecord {
  return {
    schemaVersion: 1,
    id: 't-1',
    sessionId: 's-1',
    userMessageId: 'u-1',
    assistantMessageId: 'm-1',
    startedAtUtc: '2026-12-14T10:00:00Z',
    durationMs: 4200,
    modeId: 'agent',
    providerId: 'p',
    providerKind: 'Anthropic',
    modelId: 'claude-test',
    outcome: 'completed',
    stopReason: null,
    promptTokens: 2100,
    completionTokens: 80,
    cacheReadTokens: 900,
    cacheWriteTokens: 0,
    estimatedCostUsd: 0.0123,
    contextLimitTokens: 10000,
    modelCalls: [
      {
        index: 0,
        kind: 'tool_loop',
        providerId: 'p',
        providerKind: 'Anthropic',
        modelId: 'claude-test',
        startOffsetMs: 10,
        durationMs: 1200,
        firstByteMs: 300,
        promptTokens: 1000,
        completionTokens: 40,
        cacheReadTokens: 900,
        cacheWriteTokens: 0,
        tokensEstimated: false,
        estimatedCostUsd: 0.006,
        retries: [{ attempt: 2, maxAttempts: 3, delaySeconds: 1, errorKind: 'RateLimit' }],
        fallbacks: [],
        outcome: 'tool_calls',
        toolCallsRequested: 2,
        context: makeContext(),
        requestTextStored: false
      },
      {
        index: 1,
        kind: 'tool_loop',
        providerId: 'p',
        providerKind: 'Anthropic',
        modelId: 'claude-test',
        startOffsetMs: 1500,
        durationMs: 900,
        firstByteMs: 200,
        promptTokens: 1100,
        completionTokens: 40,
        cacheReadTokens: 0,
        cacheWriteTokens: 0,
        tokensEstimated: false,
        estimatedCostUsd: 0.0063,
        retries: [],
        fallbacks: [],
        outcome: 'text',
        toolCallsRequested: 0,
        context: makeContext({
          components: [
            { key: 'system_prompt', tokens: 600, cacheable: true },
            { key: 'tool_results', tokens: 500, cacheable: false }
          ],
          totalTokens: 1100,
          cacheableTokens: 600,
          perTurnTokens: 500
        }),
        requestTextStored: false
      }
    ],
    toolCalls: [
      {
        callId: 'c1',
        name: 'read_file',
        modelCallIndex: 0,
        startOffsetMs: 1220,
        durationMs: 15,
        outcome: 'ok',
        decision: 'allowed',
        decidedBy: null,
        argumentsPreview: '{"path":"notes.txt"}',
        resultPreview: 'first note',
        hooks: []
      },
      {
        callId: 'c2',
        name: 'write_file',
        modelCallIndex: 0,
        startOffsetMs: 1240,
        durationMs: 1,
        outcome: 'denied',
        decision: 'denied',
        decidedBy: 'mode_policy',
        argumentsPreview: '{"path":"out.txt"}',
        resultPreview: 'ToolBroker Permission Denied',
        hooks: []
      }
    ],
    events: [
      { offsetMs: 5, type: 'checkpoint', text: '3 dosya' },
      { offsetMs: 2400, type: 'stop', text: 'round_limit' }
    ],
    requestTextStored: false,
    ...overrides
  };
}
