import { useEffect, useState } from 'react';

/** `pty`: interactive terminal (Electron with node-pty). `legacy`: the single-command panel. */
export type TerminalMode = 'checking' | 'pty' | 'legacy';

/**
 * Picks the terminal implementation. A plain browser (`npm run dev`) has no preload bridge, and an Electron
 * install without a working node-pty reports itself unavailable: both keep the single-command panel.
 */
export function usePtyMode(): TerminalMode {
  const bridge = window.escodeDesktop?.pty;
  const [mode, setMode] = useState<TerminalMode>(bridge ? 'checking' : 'legacy');

  useEffect(() => {
    if (!bridge) {
      setMode('legacy');
      return;
    }
    let live = true;
    bridge.isAvailable().then(
      (result) => live && setMode(result.available ? 'pty' : 'legacy'),
      () => live && setMode('legacy')
    );
    return () => {
      live = false;
    };
  }, [bridge]);

  return mode;
}
