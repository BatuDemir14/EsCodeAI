import React, { useState } from 'react';
import { GitBranch } from 'lucide-react';
import type { ChatMessage } from '../../../types/api';
import { useChatStore } from '../store';
import { ForkDialog } from './ForkDialog';

/** "Branch from here" on a stored user message (issue #60); never offered while a turn runs. */
export const ForkAction: React.FC<{ msg: ChatMessage }> = ({ msg }) => {
  const [open, setOpen] = useState(false);
  const canFork = useChatStore((s) => s.activeSession?.id === msg.sessionId);
  if (!canFork) return null;
  return (
    <>
      <button
        className="turn-footer-icon"
        style={{ display: 'inline-flex', alignItems: 'center', gap: 4, width: 'auto', padding: '2px 6px' }}
        title="Bu mesajdan başlayan yeni bir sohbet dalı aç (dosyalar geri alınmaz)"
        onClick={() => setOpen(true)}
      >
        <GitBranch size={12} /> Buradan dallan
      </button>
      {open && (
        <ForkDialog onConfirm={() => useChatStore.getState().forkFromMessage(msg.id)} onClose={() => setOpen(false)} />
      )}
    </>
  );
};
