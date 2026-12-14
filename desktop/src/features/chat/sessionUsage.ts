import type { ChatMessage } from '../../types/api';
import type { TurnUsage } from './streamReducer';

export interface SessionUsage {
  /** All input tokens, including the ones read from or written to the prompt cache. */
  promptTokens: number;
  completionTokens: number;
  cacheReadTokens: number;
  cacheCreationTokens: number;
  /** Sum of the per-turn estimates; null when no turn of the session has a known price. */
  costUsd: number | null;
  /** Turns that used tokens but have no price, so they are missing from `costUsd`. */
  unpricedTurns: number;
}

/**
 * Adds up the stored assistant turns of a session, the summary calls made for it (each summary message carries
 * the usage of the call that wrote it) and, when given, the turn that is not saved yet.
 */
export function summarizeSessionUsage(messages: readonly ChatMessage[], live: TurnUsage | null): SessionUsage {
  const total: SessionUsage = {
    promptTokens: 0,
    completionTokens: 0,
    cacheReadTokens: 0,
    cacheCreationTokens: 0,
    costUsd: null,
    unpricedTurns: 0
  };
  const add = (u: TurnUsage) => {
    if (u.promptTokens + u.completionTokens <= 0) return;
    total.promptTokens += u.promptTokens;
    total.completionTokens += u.completionTokens;
    total.cacheReadTokens += u.cacheReadTokens;
    total.cacheCreationTokens += u.cacheCreationTokens;
    if (u.estimatedCostUsd === null) total.unpricedTurns += 1;
    else total.costUsd = (total.costUsd ?? 0) + u.estimatedCostUsd;
  };

  for (const m of messages) {
    if (m.role !== 'assistant' && m.role !== 'summary') continue;
    add({
      promptTokens: m.promptTokens ?? 0,
      completionTokens: m.completionTokens ?? 0,
      cacheReadTokens: m.cacheReadTokens ?? 0,
      cacheCreationTokens: m.cacheCreationTokens ?? 0,
      estimatedCostUsd: m.estimatedCostUsd ?? null
    });
  }
  if (live) add(live);
  return total;
}

/** "≈ $0.0123" below one cent, "≈ $1.23" above: always marked as an estimate. */
export function formatCostUsd(cost: number): string {
  return `≈ $${cost < 0.01 ? cost.toFixed(4) : cost.toFixed(2)}`;
}

/** 950 -> "950", 12 345 -> "12.3k", 2 500 000 -> "2.5M". */
export function formatTokenCount(tokens: number): string {
  if (tokens < 1000) return String(tokens);
  if (tokens < 1_000_000) return `${(tokens / 1000).toFixed(1)}k`;
  return `${(tokens / 1_000_000).toFixed(1)}M`;
}
