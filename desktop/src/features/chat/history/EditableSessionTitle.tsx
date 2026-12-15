import React, { useState } from 'react';
import { GitBranch, Pencil, Pin } from 'lucide-react';
import { useChatStore } from '../store';
import { RenameInput } from './RenameInput';

/** The chat header's session title; the pencil (or a double click) renames a stored session in place. */
export const EditableSessionTitle: React.FC = () => {
  const session = useChatStore((s) => s.activeSession);
  const [renaming, setRenaming] = useState(false);
  const title = session?.title || 'Yeni Sohbet';

  if (renaming && session) {
    return (
      <RenameInput
        initial={session.title}
        onSave={async (next) => {
          const ok = await useChatStore.getState().renameSession(session.id, next);
          if (ok) setRenaming(false);
          return ok;
        }}
        onCancel={() => setRenaming(false)}
      />
    );
  }

  return (
    <>
      {session?.isPinned && <Pin size={11} className="chat-history-pin-mark" aria-label="Sabitlendi" />}
      {session?.forkedFromSessionId && <GitBranch size={11} aria-label="Dal" />}
      <span className="chat-title-text" onDoubleClick={() => session && setRenaming(true)} title={title}>
        {title}
      </span>
      {session && (
        <button
          className="icon-btn"
          style={{ color: '#8b8d97' }}
          title="Sohbeti yeniden adlandır"
          aria-label="Sohbeti yeniden adlandır"
          onClick={() => setRenaming(true)}
        >
          <Pencil size={12} />
        </button>
      )}
    </>
  );
};
