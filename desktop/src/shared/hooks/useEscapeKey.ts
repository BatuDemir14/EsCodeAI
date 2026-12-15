import { useEffect, useRef } from 'react';

/**
 * Calls `onEscape` when Escape is pressed anywhere while the component is mounted, so a dialog closes with Escape
 * even when the focus is not inside it (e.g. after a click on the backdrop or the page).
 */
export function useEscapeKey(onEscape: () => void, enabled = true): void {
  const latest = useRef(onEscape);
  latest.current = onEscape;
  useEffect(() => {
    if (!enabled) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || e.defaultPrevented) return;
      latest.current();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [enabled]);
}
