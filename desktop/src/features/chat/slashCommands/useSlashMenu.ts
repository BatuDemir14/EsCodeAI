import type React from 'react';
import { useId, useMemo, useState } from 'react';
import { filterCommands, slashQuery, type ActionCommandName, type ComposerCommand } from './registry';

interface UseSlashMenuArgs {
  prompt: string;
  commands: ComposerCommand[];
  onPromptChange: (next: string) => void;
  onRunAction: (name: ActionCommandName) => void;
}

export interface SlashMenu {
  open: boolean;
  items: ComposerCommand[];
  activeIndex: number;
  listboxId: string;
  optionId: (index: number) => string;
  /** Picks a command. `run`: an app command without arguments runs at once; anything else is completed in the input. */
  choose: (command: ComposerCommand, run: boolean) => void;
  setActiveIndex: (index: number) => void;
  /** Handles the menu keys; returns true when the key was used (the caller must then ignore it). */
  handleKeyDown: (e: React.KeyboardEvent) => boolean;
}

/**
 * The `/` command menu of the composer: open while the input starts with `/` and the name is being typed,
 * filtered by it, driven by ArrowUp/ArrowDown, Enter, Tab and Escape while focus stays in the input
 * (`aria-activedescendant` points at the highlighted option).
 */
export function useSlashMenu({ prompt, commands, onPromptChange, onRunAction }: UseSlashMenuArgs): SlashMenu {
  const baseId = useId();
  const query = slashQuery(prompt);
  const items = useMemo(() => (query === null ? [] : filterCommands(commands, query)), [commands, query]);
  // The highlight belongs to one query: typing another letter starts again at the first match.
  const [highlight, setHighlight] = useState<{ query: string | null; index: number }>({ query: null, index: 0 });
  const [dismissedFor, setDismissedFor] = useState<string | null>(null);

  const open = query !== null && items.length > 0 && dismissedFor !== prompt;
  const activeIndex = highlight.query === query ? Math.min(highlight.index, Math.max(0, items.length - 1)) : 0;
  const setActiveIndex = (index: number) => setHighlight({ query, index });

  const choose = (command: ComposerCommand, run: boolean) => {
    if (run && command.kind === 'action' && !command.acceptsArguments) {
      onPromptChange('');
      onRunAction(command.name as ActionCommandName);
      return;
    }
    onPromptChange(`/${command.name} `);
  };

  const handleKeyDown = (e: React.KeyboardEvent): boolean => {
    if (!open) return false;
    switch (e.key) {
      case 'ArrowDown':
        setActiveIndex((activeIndex + 1) % items.length);
        break;
      case 'ArrowUp':
        setActiveIndex((activeIndex - 1 + items.length) % items.length);
        break;
      case 'Enter':
        if (e.shiftKey) return false;
        choose(items[activeIndex], true);
        break;
      case 'Tab':
        if (e.shiftKey) return false;
        choose(items[activeIndex], false);
        break;
      case 'Escape':
        setDismissedFor(prompt);
        break;
      default:
        return false;
    }
    e.preventDefault();
    return true;
  };

  return {
    open,
    items,
    activeIndex,
    listboxId: `${baseId}-slash-menu`,
    optionId: (index) => `${baseId}-slash-option-${index}`,
    choose,
    setActiveIndex,
    handleKeyDown
  };
}
