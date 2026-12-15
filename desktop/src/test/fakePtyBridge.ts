import { vi } from 'vitest';
import type { PtyBridge } from '../types/api';

/** In-memory stand-in for the Electron preload bridge (`window.escodeDesktop.pty`). */
export function makeFakePtyBridge(options: { available?: boolean } = {}) {
  const dataListeners = new Set<(id: string, data: string) => void>();
  const exitListeners = new Set<(id: string, info: { exitCode: number; signal: number }) => void>();
  let created = 0;
  const bridge = {
    isAvailable: vi.fn(async () => ({ available: options.available ?? true })),
    create: vi.fn(async ({ cwd }: { cwd: string; cols: number; rows: number }) => ({
      id: `session-${++created}`,
      shell: 'sh',
      cwd
    })),
    kill: vi.fn(async () => true),
    write: vi.fn(),
    resize: vi.fn(),
    ack: vi.fn(),
    onData: vi.fn((listener: (id: string, data: string) => void) => {
      dataListeners.add(listener);
      return () => dataListeners.delete(listener);
    }),
    onExit: vi.fn((listener: (id: string, info: { exitCode: number; signal: number }) => void) => {
      exitListeners.add(listener);
      return () => exitListeners.delete(listener);
    })
  } satisfies PtyBridge;

  return {
    bridge,
    /** Simulates shell output / exit arriving from the main process. */
    emitData: (id: string, data: string) => dataListeners.forEach((l) => l(id, data)),
    emitExit: (id: string, exitCode = 0) => exitListeners.forEach((l) => l(id, { exitCode, signal: 0 })),
    listenerCount: () => dataListeners.size + exitListeners.size,
    install: () => {
      window.escodeDesktop = {
        isElectron: true,
        openDirectoryDialog: async () => null,
        getBackendUrl: async () => '',
        pty: bridge
      };
    }
  };
}

/** jsdom has no matchMedia; xterm.js asks for it when a terminal is opened. */
export function stubMatchMedia(): void {
  window.matchMedia = ((query: string) => ({
    matches: false,
    media: query,
    onchange: null,
    addListener: () => {},
    removeListener: () => {},
    addEventListener: () => {},
    removeEventListener: () => {},
    dispatchEvent: () => false
  })) as typeof window.matchMedia;
}
