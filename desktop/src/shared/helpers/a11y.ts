import type { KeyboardEvent, MouseEvent } from 'react';

type ActivateEvent = MouseEvent<HTMLElement> | KeyboardEvent<HTMLElement>;

/**
 * Props that make a non-button element behave like a button for mouse and keyboard users:
 * focusable, announced as a button, activated by click, Enter or Space.
 * Key presses that bubble up from nested controls are ignored.
 */
export function pressable(onActivate: (e: ActivateEvent) => void) {
  return {
    role: 'button' as const,
    tabIndex: 0,
    onClick: (e: MouseEvent<HTMLElement>) => onActivate(e),
    onKeyDown: (e: KeyboardEvent<HTMLElement>) => {
      if (e.target !== e.currentTarget) return;
      if (e.key === 'Enter' || e.key === ' ') {
        e.preventDefault();
        onActivate(e);
      }
    }
  };
}
