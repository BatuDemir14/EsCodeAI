import React from 'react';
import { formatCostUsd, formatTokenCount, summarizeSessionUsage } from '../sessionUsage';
import { useChatStore } from '../store';

/** Chat header badge: estimated cost of the open session when the model has a price, otherwise tokens only. */
export const SessionUsageBadge: React.FC = () => {
  const activeSession = useChatStore((s) => s.activeSession);
  const turnUsage = useChatStore((s) => s.turnUsage);
  const resolvedSessionId = useChatStore((s) => s.resolvedSessionId);

  const live = turnUsage && (!activeSession || activeSession.id === resolvedSessionId) ? turnUsage : null;
  const usage = summarizeSessionUsage(activeSession?.messages ?? [], live);
  const totalTokens = usage.promptTokens + usage.completionTokens;
  if (totalTokens <= 0) return null;

  const tokensText = `${formatTokenCount(totalTokens)} token`;
  const details = [
    `Giriş: ${usage.promptTokens} token (önbellekten okunan ${usage.cacheReadTokens}, önbelleğe yazılan ${usage.cacheCreationTokens})`,
    `Çıkış: ${usage.completionTokens} token`,
    usage.costUsd === null
      ? 'Bu modelin fiyatı tanımlı değil; yalnızca token gösteriliyor (Model Studio’dan fiyat girilebilir).'
      : 'Maliyet, tanımlı liste fiyatlarıyla hesaplanan bir tahmindir; sağlayıcı faturası farklı olabilir.',
    usage.costUsd !== null && usage.unpricedTurns > 0
      ? `${usage.unpricedTurns} yanıtın fiyatı bilinmiyor; maliyete dahil değil.`
      : ''
  ].filter(Boolean);

  return (
    <span
      className="chip"
      style={{ fontSize: 10.5, flexShrink: 0 }}
      title={details.join('\n')}
      data-testid="session-usage"
    >
      {usage.costUsd === null
        ? tokensText
        : `${formatCostUsd(usage.costUsd)}${usage.unpricedTurns > 0 ? '+' : ''} · ${tokensText}`}
    </span>
  );
};
