import type { Platform } from '../../../shared/helpers/platform';

export type ChatShortcut = 'newChat' | 'history' | 'nextTab' | 'previousTab';

/** The parts of a keyboard event the matcher looks at. */
export interface ShortcutKeyEvent {
  key: string;
  code?: string;
  ctrlKey: boolean;
  metaKey: boolean;
  shiftKey: boolean;
  altKey: boolean;
}

/**
 * Chat shortcuts (issue #60). The modifier is Ctrl on Windows/Linux and Cmd on macOS, always with Shift, so none
 * of them takes a key Monaco, the terminal or Electron already use: not Ctrl/Cmd+N, +W, +H or +Tab alone, not
 * Monaco's Ctrl/Cmd+Shift+O (go to symbol), +G (find previous on macOS), +K, +L, +P or +[ / ] (folding on
 * Windows/Linux), not the terminal's Ctrl+Shift+C/V and not the composer's Shift+Tab (#55). Alt is never part of
 * one: on Windows Ctrl+Alt is AltGr, which types characters on Turkish keyboards.
 *   new chat              Ctrl+Shift+N              / Cmd+Shift+N
 *   history               Ctrl+Shift+H              / Cmd+Shift+H
 *   next / previous tab   Ctrl+Tab, Ctrl+Shift+Tab  / Cmd+Shift+] and Cmd+Shift+[
 *                         (Cmd+Tab belongs to macOS; Ctrl+Tab works there too, as in browsers)
 */
export const SHORTCUT_LABELS: Record<Platform, Record<ChatShortcut, string>> = {
  mac: { newChat: '⌘⇧N', history: '⌘⇧H', nextTab: '⌘⇧]', previousTab: '⌘⇧[' },
  windows: { newChat: 'Ctrl+Shift+N', history: 'Ctrl+Shift+H', nextTab: 'Ctrl+Tab', previousTab: 'Ctrl+Shift+Tab' },
  linux: { newChat: 'Ctrl+Shift+N', history: 'Ctrl+Shift+H', nextTab: 'Ctrl+Tab', previousTab: 'Ctrl+Shift+Tab' }
};

/** The same shortcuts in the `aria-keyshortcuts` format. */
export const SHORTCUT_ARIA: Record<Platform, Record<ChatShortcut, string>> = {
  mac: { newChat: 'Meta+Shift+N', history: 'Meta+Shift+H', nextTab: 'Meta+Shift+]', previousTab: 'Meta+Shift+[' },
  windows: {
    newChat: 'Control+Shift+N',
    history: 'Control+Shift+H',
    nextTab: 'Control+Tab',
    previousTab: 'Control+Shift+Tab'
  },
  linux: {
    newChat: 'Control+Shift+N',
    history: 'Control+Shift+H',
    nextTab: 'Control+Tab',
    previousTab: 'Control+Shift+Tab'
  }
};

/** Letter of the key, by physical position when known (so a Turkish or other layout still matches). */
function letter(e: ShortcutKeyEvent): string {
  if (e.code?.startsWith('Key')) return e.code.slice(3).toLowerCase();
  return e.key.toLowerCase();
}

/** The chat shortcut the event stands for on this platform, or null. */
export function matchChatShortcut(e: ShortcutKeyEvent, platform: Platform): ChatShortcut | null {
  if (e.altKey) return null;
  const mac = platform === 'mac';

  // Tab switching with Ctrl works everywhere (on macOS too, as in browsers).
  if (e.ctrlKey && !e.metaKey && e.key === 'Tab') return e.shiftKey ? 'previousTab' : 'nextTab';

  const mod = mac ? e.metaKey && !e.ctrlKey : e.ctrlKey && !e.metaKey;
  if (!mod || !e.shiftKey) return null;
  if (mac && (e.code === 'BracketRight' || e.key === ']' || e.key === '}')) return 'nextTab';
  if (mac && (e.code === 'BracketLeft' || e.key === '[' || e.key === '{')) return 'previousTab';
  const key = letter(e);
  if (key === 'n') return 'newChat';
  if (key === 'h') return 'history';
  return null;
}
