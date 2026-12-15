import React from 'react';
import { PanelRightOpen } from 'lucide-react';
import { useLayoutStore } from '../../../app/layoutStore';

/** Thin strip shown instead of the chat pane while it is collapsed. */
export const CollapsedChatStrip: React.FC = () => (
  <div className="collapsed-chat-strip">
    <button
      className="icon-btn"
      title="AI Agent Chat Panelini Genişlet"
      aria-label="AI Agent Chat Panelini Genişlet"
      onClick={() => useLayoutStore.getState().setShowChatPane(true)}
    >
      <PanelRightOpen size={16} color="var(--accent)" />
    </button>
  </div>
);
