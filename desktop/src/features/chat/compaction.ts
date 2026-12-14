import type { ChatCompactionResult, ChatMessage } from '../../types/api';
import type { ContextUsage } from './streamReducer';

/**
 * Mirrors a backend compaction in the message list on screen: the replaced messages are flagged (never
 * removed) and the summary is placed right after the last of them. Applying the same result twice is a no-op.
 */
export function applyCompaction(messages: readonly ChatMessage[], result: ChatCompactionResult): ChatMessage[] {
  const summary = result.summary;
  if (result.status !== 'Compacted' || !summary) return [...messages];

  const replaced = new Set(result.compactedMessageIds ?? []);
  const next = messages
    .filter((m) => m.id !== summary.id)
    .map((m) => (replaced.has(m.id) && !m.isCompacted ? { ...m, isCompacted: true } : m));

  let insertAt = 0;
  next.forEach((m, i) => {
    if (replaced.has(m.id) && m.role !== 'summary') insertAt = i + 1;
  });
  next.splice(insertAt, 0, summary);
  return next;
}

/**
 * Context size to show for a session: the live value when there is one, otherwise the most recent stored
 * measurement: the last assistant turn, or a manual summary made after it.
 */
export function contextUsageOf(messages: readonly ChatMessage[], live: ContextUsage | null): ContextUsage | null {
  if (live && live.limitTokens > 0) return live;

  let best: { at: number; usage: ContextUsage } | null = null;
  for (const m of messages) {
    if (!m.contextUsedTokens || !m.contextLimitTokens) continue;
    if (m.role !== 'assistant' && m.role !== 'summary') continue;
    const at = Date.parse((m.role === 'summary' && m.compactedAtUtc) || m.createdAtUtc) || 0;
    if (!best || at >= best.at) {
      best = { at, usage: { usedTokens: m.contextUsedTokens, limitTokens: m.contextLimitTokens } };
    }
  }
  return best?.usage ?? null;
}

/** Whole percent of the input budget in use, capped at 100. */
export function contextPercent(usage: ContextUsage): number {
  if (usage.limitTokens <= 0) return 0;
  return Math.min(100, Math.max(0, Math.round((usage.usedTokens / usage.limitTokens) * 100)));
}
