import { useEffect, useRef } from 'react';

/**
 * Keeps the composer's unsent text per chat tab (issue #60): switching tabs stores the text of the tab that is
 * left and brings back the one of the tab that is shown.
 */
export function useTabDraft(activeTabId: string, prompt: string, setPrompt: (next: string) => void): void {
  const drafts = useRef(new Map<string, string>());
  const shownTab = useRef(activeTabId);
  const latest = useRef(prompt);
  latest.current = prompt;

  useEffect(() => {
    if (shownTab.current === activeTabId) return;
    drafts.current.set(shownTab.current, latest.current);
    shownTab.current = activeTabId;
    setPrompt(drafts.current.get(activeTabId) ?? '');
    drafts.current.delete(activeTabId);
  }, [activeTabId, setPrompt]);
}
