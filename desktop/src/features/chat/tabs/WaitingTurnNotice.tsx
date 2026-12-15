import React from 'react';
import { Hourglass } from 'lucide-react';
import { useChatStore } from '../store';

/** Shown while this tab's message waits for another tab's turn on the same workspace folders to end. */
export const WaitingTurnNotice: React.FC = () => {
  const waiting = useChatStore((s) => s.waitingTurn);
  if (!waiting) return null;
  return (
    <div className="chat-session-notice" data-kind="waiting" role="status">
      <Hourglass size={13} aria-hidden="true" style={{ flexShrink: 0, marginTop: 2 }} />
      <span style={{ flex: 1 }}>
        Bu çalışma alanında başka bir sekmede bir tur sürüyor. Aynı dosyalara aynı anda yazılmaması için mesajınız o tur
        bitince otomatik gönderilecek: “{waiting[0].slice(0, 80)}”
      </span>
      <button
        className="btn"
        style={{ padding: '2px 8px' }}
        onClick={() => useChatStore.getState().cancelWaitingTurn()}
      >
        Vazgeç
      </button>
    </div>
  );
};
