import React, { useEffect, useRef } from 'react';
import { FitAddon } from '@xterm/addon-fit';
import { Terminal } from '@xterm/xterm';
import type { IMarker } from '@xterm/xterm';
import '@xterm/xterm/css/xterm.css';
import { lastCommandText } from '../pty/lastCommand';
import { terminalRuntime } from '../pty/runtime';
import { attachPtySession } from '../pty/session';
import { xtermThemeFor } from '../pty/xtermTheme';
import { usePtyTabsStore } from '../ptyStore';

interface XtermViewProps {
  tabId: string;
  /** Workspace root the shell starts in. */
  cwd: string;
  /** False while the tab (or the whole dock) is hidden; the session keeps running. */
  visible: boolean;
  onSelectText: (text: string) => void;
}

/**
 * Copy / paste on Windows and Linux, where Ctrl+C must stay "interrupt": Ctrl+Shift+C copies the selection
 * and Ctrl+Shift+V pastes (the browser's own paste event, which xterm handles). macOS uses Cmd+C / Cmd+V.
 */
function handleClipboardKeys(term: Terminal, event: KeyboardEvent): boolean {
  if (event.type !== 'keydown' || !event.ctrlKey || !event.shiftKey) return true;
  if (event.code === 'KeyC') {
    if (term.hasSelection()) document.execCommand('copy');
    event.preventDefault();
    return false;
  }
  return event.code !== 'KeyV';
}

/**
 * One interactive terminal: an xterm.js emulator bound to a shell session in the Electron main process.
 * Shell output is only ever fed to the emulator's parser. Deliberately not enabled: clickable links (OSC 8
 * links are inert, plain URLs are not linkified), clipboard writes from the shell (OSC 52) and title changes.
 */
const XtermView: React.FC<XtermViewProps> = ({ tabId, cwd, visible, onSelectText }) => {
  const hostRef = useRef<HTMLDivElement>(null);
  const fitRef = useRef<() => void>(() => {});
  const termRef = useRef<Terminal | null>(null);
  const selectRef = useRef(onSelectText);
  selectRef.current = onSelectText;

  useEffect(() => {
    const host = hostRef.current;
    const bridge = window.escodeDesktop?.pty;
    if (!host || !bridge) return;

    const fontFamily = getComputedStyle(host).getPropertyValue('--font-mono').trim() || 'Menlo, Consolas, monospace';
    const term = new Terminal({
      fontFamily,
      fontSize: 12,
      cursorBlink: true,
      scrollback: 5000,
      theme: xtermThemeFor(host),
      // OSC 8 hyperlinks stay inert: terminal output must not be able to open anything.
      linkHandler: { activate: () => {} }
    });
    const fitAddon = new FitAddon();
    term.loadAddon(fitAddon);
    term.open(host);
    term.attachCustomKeyEventHandler((event) => handleClipboardKeys(term, event));
    termRef.current = term;

    const fit = () => {
      if (host.offsetWidth === 0 || host.offsetHeight === 0) return;
      try {
        fitAddon.fit();
      } catch {
        // the renderer is not measurable yet; the next resize fits again
      }
    };
    fitRef.current = fit;
    fit();

    // Row where the user last pressed Enter at the shell prompt: start of "the last command".
    let marker: IMarker | undefined;
    const enter = term.onData((data) => {
      if (!data.includes('\r') || term.buffer.active.type !== 'normal') return;
      marker?.dispose();
      marker = term.registerMarker(0);
    });
    const selection = term.onSelectionChange(() => selectRef.current(term.getSelection().trim()));

    const setStatus = usePtyTabsStore.getState().setTabStatus;
    const endSession = attachPtySession({
      term,
      bridge,
      cwd,
      onStatus: (status, detail) => setStatus(tabId, status, detail)
    });
    const unregister = terminalRuntime.register(tabId, {
      getSelection: () => term.getSelection(),
      getLastCommandOutput: () =>
        lastCommandText(term.buffer.active, marker?.isDisposed ? undefined : marker?.line, term.rows),
      focus: () => term.focus()
    });

    const resizeObserver = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(fit);
    resizeObserver?.observe(host);
    // Follow the app's dark / light setting.
    const themed = host.closest('[data-theme]');
    const themeObserver = new MutationObserver(() => {
      term.options.theme = xtermThemeFor(host);
    });
    if (themed) themeObserver.observe(themed, { attributes: true, attributeFilter: ['data-theme'] });

    return () => {
      themeObserver.disconnect();
      resizeObserver?.disconnect();
      unregister();
      endSession();
      enter.dispose();
      selection.dispose();
      termRef.current = null;
      fitRef.current = () => {};
      term.dispose();
    };
  }, [tabId, cwd]);

  useEffect(() => {
    if (!visible) return;
    fitRef.current();
    termRef.current?.focus();
  }, [visible]);

  return <div ref={hostRef} className="pty-terminal" data-testid={`pty-terminal-${tabId}`} />;
};

export default XtermView;
