import React from 'react';
import { GitBranch } from 'lucide-react';
import { useChatStore } from '../store';

/** Shown at the top of a forked chat: where it came from and that files and restore points were not carried. */
export const ForkNotice: React.FC = () => {
  const forkedFrom = useChatStore((s) => s.activeSession?.forkedFromSessionId);
  const originTitle = useChatStore((s) => s.sessions.find((x) => x.id === forkedFrom)?.title);
  if (!forkedFrom) return null;
  return (
    <div className="chat-session-notice" role="note">
      <GitBranch size={13} aria-hidden="true" style={{ flexShrink: 0, marginTop: 2 }} />
      <span>
        Bu sohbet {originTitle ? `“${originTitle}”` : 'başka bir'} sohbetten dallandı. Dosyalar dallanma anına geri
        alınmadı; önceki mesajların geri yükleme noktaları asıl sohbette kalır.
      </span>
    </div>
  );
};
