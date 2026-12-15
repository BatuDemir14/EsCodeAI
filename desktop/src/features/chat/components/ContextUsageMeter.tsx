import React from 'react';
import { ListCollapse } from 'lucide-react';
import { contextPercent, contextUsageOf } from '../compaction';
import { formatTokenCount } from '../sessionUsage';
import { useChatStore } from '../store';

const NO_MESSAGES: never[] = [];

/** Chat header: how full the model's context is, and the "Özetle" action that summarises older messages now. */
export const ContextUsageMeter: React.FC = () => {
  const activeSession = useChatStore((s) => s.activeSession);
  const liveUsage = useChatStore((s) => s.contextUsage);
  const resolvedSessionId = useChatStore((s) => s.resolvedSessionId);
  const isStreaming = useChatStore((s) => s.isStreaming);
  const isCompacting = useChatStore((s) => s.isCompacting);

  if (!activeSession) return null;

  const messages = activeSession.messages ?? NO_MESSAGES;
  const live = liveUsage && (!resolvedSessionId || resolvedSessionId === activeSession.id) ? liveUsage : null;
  const usage = contextUsageOf(messages, live);
  const percent = usage ? contextPercent(usage) : null;
  const canCompact = !isStreaming && !isCompacting && messages.length > 0;

  return (
    <>
      {usage && percent !== null && (
        <span
          className="chip"
          style={{ fontSize: 10.5, flexShrink: 0, color: percent >= 80 ? '#fbbf24' : undefined }}
          title={`Bağlam kullanımı: ${formatTokenCount(usage.usedTokens)} / ${formatTokenCount(usage.limitTokens)} giriş tokenı (son model isteği). Dolduğunda eski mesajlar özetlenir.`}
          data-testid="context-usage"
          role="meter"
          aria-label="Bağlam kullanımı"
          aria-valuemin={0}
          aria-valuemax={100}
          aria-valuenow={percent}
        >
          Bağlam %{percent}
        </span>
      )}
      <button
        className="icon-btn"
        title={isCompacting ? 'Sohbet özetleniyor…' : 'Özetle: eski mesajları özetleyerek bağlamı boşalt'}
        aria-label="Özetle"
        disabled={!canCompact}
        onClick={() => void useChatStore.getState().compactSession()}
      >
        <ListCollapse size={14} />
      </button>
    </>
  );
};
