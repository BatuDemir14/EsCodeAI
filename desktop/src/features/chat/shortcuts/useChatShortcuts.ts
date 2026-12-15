import { useEffect } from 'react';
import { useLayoutStore } from '../../../app/layoutStore';
import { detectPlatform } from '../../../shared/helpers/platform';
import { useChatStore } from '../store';
import { matchChatShortcut, type ChatShortcut } from './chatShortcuts';

/** Runs a chat shortcut; the chat pane is shown first when it is collapsed. */
export function runChatShortcut(shortcut: ChatShortcut): void {
  const chat = useChatStore.getState();
  if (shortcut === 'nextTab' || shortcut === 'previousTab') {
    chat.cycleTab(shortcut === 'nextTab' ? 1 : -1);
    return;
  }
  useLayoutStore.getState().setShowChatPane(true);
  if (shortcut === 'newChat') {
    chat.setShowHistory(false);
    chat.newChatTab();
  } else {
    chat.setShowHistory((open) => !open);
  }
}

/**
 * Installs the chat shortcuts for the whole window. Listens in the capture phase so the editor and the terminal
 * never see these keys (none of them is one they use).
 */
export function useChatShortcuts(): void {
  useEffect(() => {
    const platform = detectPlatform();
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.repeat) return;
      const shortcut = matchChatShortcut(e, platform);
      if (!shortcut) return;
      e.preventDefault();
      e.stopPropagation();
      runChatShortcut(shortcut);
    };
    window.addEventListener('keydown', onKeyDown, true);
    return () => window.removeEventListener('keydown', onKeyDown, true);
  }, []);
}
