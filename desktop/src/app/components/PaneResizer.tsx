import React from 'react';
import { usePaneResize } from '../hooks/usePaneResize';
import { clampChatWidth, clampSidebarWidth, DEFAULT_CHAT_WIDTH, DEFAULT_SIDEBAR_WIDTH } from '../layoutMath';
import { useLayoutStore } from '../layoutStore';

const KEYBOARD_STEP = 16;

const TITLES = {
  sidebar: 'Sürükleyerek Sol Panel genişliğini ayarla (Sıfırlamak için çift tıkla)',
  chat: 'Sürükleyerek Chat Paneli genişliğini ayarla (Sıfırlamak için çift tıkla)'
} as const;

/** Vertical splitter between the centre pane and the sidebar / chat pane. */
export const PaneResizer: React.FC<{ target: 'sidebar' | 'chat' }> = ({ target }) => {
  const startResize = usePaneResize();
  const dragging = useLayoutStore((s) => s.activeDragTarget === target);
  const width = useLayoutStore((s) => (target === 'sidebar' ? s.sidebarWidth : s.chatWidth));

  const resizeBy = (delta: number) => {
    const s = useLayoutStore.getState();
    if (target === 'sidebar') {
      s.setSidebarWidth(clampSidebarWidth(s.sidebarWidth + delta, window.innerWidth, s.showChatPane ? s.chatWidth : 0));
    } else {
      s.setChatWidth(clampChatWidth(s.chatWidth - delta, window.innerWidth, s.showSidebar ? s.sidebarWidth : 0));
    }
  };

  return (
    // The WAI-ARIA "window splitter" pattern is a focusable separator; jsx-a11y classifies `separator` as
    // non-interactive and has no option to allow this pattern.
    // eslint-disable-next-line jsx-a11y/no-noninteractive-element-interactions
    <div
      className={`pane-resizer-x ${dragging ? 'dragging' : ''}`}
      role="separator"
      aria-orientation="vertical"
      aria-label={target === 'sidebar' ? 'Sol panel genişliği' : 'Chat paneli genişliği'}
      aria-valuenow={Math.round(width)}
      // eslint-disable-next-line jsx-a11y/no-noninteractive-tabindex -- focusable splitter, see above
      tabIndex={0}
      onMouseDown={(e) => startResize(target, e)}
      onDoubleClick={() =>
        target === 'sidebar'
          ? useLayoutStore.getState().setSidebarWidth(DEFAULT_SIDEBAR_WIDTH)
          : useLayoutStore.getState().setChatWidth(DEFAULT_CHAT_WIDTH)
      }
      onKeyDown={(e) => {
        if (e.key === 'ArrowLeft') resizeBy(-KEYBOARD_STEP);
        else if (e.key === 'ArrowRight') resizeBy(KEYBOARD_STEP);
      }}
      title={TITLES[target]}
    />
  );
};
