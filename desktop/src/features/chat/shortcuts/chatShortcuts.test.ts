import { renderHook } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useLayoutStore } from '../../../app/layoutStore';
import { detectPlatform } from '../../../shared/helpers/platform';
import { makeSession } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useChatStore } from '../store';
import { matchChatShortcut, type ShortcutKeyEvent } from './chatShortcuts';
import { useChatShortcuts } from './useChatShortcuts';

const key = (k: string, mods: Partial<ShortcutKeyEvent> = {}): ShortcutKeyEvent => ({
  key: k,
  code: /^[a-z]$/i.test(k) ? `Key${k.toUpperCase()}` : undefined,
  ctrlKey: false,
  metaKey: false,
  shiftKey: false,
  altKey: false,
  ...mods
});

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('chat shortcuts', () => {
  it('uses Ctrl+Shift on Windows and Linux', () => {
    for (const platform of ['windows', 'linux'] as const) {
      expect(matchChatShortcut(key('N', { ctrlKey: true, shiftKey: true }), platform)).toBe('newChat');
      expect(matchChatShortcut(key('H', { ctrlKey: true, shiftKey: true }), platform)).toBe('history');
      expect(matchChatShortcut(key('Tab', { ctrlKey: true }), platform)).toBe('nextTab');
      expect(matchChatShortcut(key('Tab', { ctrlKey: true, shiftKey: true }), platform)).toBe('previousTab');
      // Cmd does nothing here.
      expect(matchChatShortcut(key('n', { metaKey: true, shiftKey: true }), platform)).toBeNull();
    }
  });

  it('uses Cmd+Shift on macOS, with Cmd+Shift+] / [ for the tabs (Cmd+Tab belongs to the system)', () => {
    expect(matchChatShortcut(key('n', { metaKey: true, shiftKey: true }), 'mac')).toBe('newChat');
    expect(matchChatShortcut(key('h', { metaKey: true, shiftKey: true }), 'mac')).toBe('history');
    expect(matchChatShortcut({ ...key('}', { metaKey: true, shiftKey: true }), code: 'BracketRight' }, 'mac')).toBe(
      'nextTab'
    );
    expect(matchChatShortcut({ ...key('{', { metaKey: true, shiftKey: true }), code: 'BracketLeft' }, 'mac')).toBe(
      'previousTab'
    );
    expect(matchChatShortcut(key('Tab', { ctrlKey: true }), 'mac')).toBe('nextTab');
    expect(matchChatShortcut(key('n', { ctrlKey: true, shiftKey: true }), 'mac')).toBeNull();
  });

  it('leaves the keys of the editor, the terminal, the composer and AltGr alone', () => {
    const platforms = ['windows', 'linux', 'mac'] as const;
    for (const platform of platforms) {
      const mod = platform === 'mac' ? { metaKey: true } : { ctrlKey: true };
      expect(matchChatShortcut(key('n', mod), platform)).toBeNull(); // Ctrl/Cmd+N
      expect(matchChatShortcut(key('h', mod), platform)).toBeNull(); // replace / hide
      expect(matchChatShortcut(key('o', { ...mod, shiftKey: true }), platform)).toBeNull(); // go to symbol
      expect(matchChatShortcut(key('g', { ...mod, shiftKey: true }), platform)).toBeNull(); // find previous
      expect(matchChatShortcut(key('c', { ...mod, shiftKey: true }), platform)).toBeNull(); // terminal copy
      expect(matchChatShortcut(key('Tab', { shiftKey: true }), platform)).toBeNull(); // permission mode (#55)
      expect(matchChatShortcut(key('n', { ...mod, shiftKey: true, altKey: true }), platform)).toBeNull();
    }
    expect(
      matchChatShortcut({ ...key('[', { ctrlKey: true, shiftKey: true }), code: 'BracketLeft' }, 'windows')
    ).toBeNull();
  });

  it('matches by key position, so other keyboard layouts work', () => {
    expect(matchChatShortcut({ ...key('н', { ctrlKey: true, shiftKey: true }), code: 'KeyN' }, 'windows')).toBe(
      'newChat'
    );
  });

  it('the window listener opens the history, starts a new chat and switches tabs', () => {
    renderHook(() => useChatShortcuts());
    useLayoutStore.setState({ showChatPane: false });
    useChatStore.setState({ activeSession: makeSession() });
    const platformMod = detectPlatform() === 'mac' ? { metaKey: true } : { ctrlKey: true };
    const press = (init: KeyboardEventInit) => {
      const evt = new KeyboardEvent('keydown', { bubbles: true, cancelable: true, ...init });
      window.dispatchEvent(evt);
      return evt;
    };

    const history = press({ key: 'H', code: 'KeyH', shiftKey: true, ...platformMod });
    expect(history.defaultPrevented).toBe(true);
    expect(useLayoutStore.getState().showChatPane).toBe(true);
    expect(useChatStore.getState().showHistory).toBe(true);

    const first = useChatStore.getState().activeTabId;
    press({ key: 'N', code: 'KeyN', shiftKey: true, ...platformMod });
    expect(useChatStore.getState().showHistory).toBe(false);
    expect(useChatStore.getState().tabOrder).toHaveLength(2);
    expect(useChatStore.getState().activeTabId).not.toBe(first);

    press({ key: 'Tab', ctrlKey: true });
    expect(useChatStore.getState().activeTabId).toBe(first);
    press({ key: 'Tab', ctrlKey: true, shiftKey: true });
    expect(useChatStore.getState().activeTabId).not.toBe(first);

    const plain = press({ key: 'n', code: 'KeyN' });
    expect(plain.defaultPrevented).toBe(false);
  });
});
