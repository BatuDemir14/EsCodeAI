import type { PtyBridge } from '../../../types/api';
import { errorMessage } from '../../../shared/helpers/errors';
import type { PtyTabStatus } from '../ptyStore';

/** The parts of an xterm `Terminal` a session needs. */
export interface SessionTerminal {
  cols: number;
  rows: number;
  write(data: string, callback?: () => void): void;
  onData(listener: (data: string) => void): { dispose(): void };
  onResize(listener: (size: { cols: number; rows: number }) => void): { dispose(): void };
}

export interface PtySessionOptions {
  term: SessionTerminal;
  bridge: PtyBridge;
  /** Workspace root the shell starts in; the main process re-checks it. */
  cwd: string;
  onStatus: (status: PtyTabStatus, detail?: { exitCode?: number; error?: string }) => void;
}

/** One write() to the main process stays far below its per-message limit; a big paste is sent in pieces. */
export const INPUT_CHUNK_CHARS = 16 * 1024;

/**
 * Connects a terminal emulator to a new shell session: keystrokes go to the shell, shell output goes to the
 * emulator (and nowhere else) and is acknowledged once rendered. Returns a function that ends the session.
 */
export function attachPtySession({ term, bridge, cwd, onStatus }: PtySessionOptions): () => void {
  let sessionId: string | null = null;
  let disposed = false;
  // Output that arrives before create() resolved (the id is not known yet).
  let early: Array<[string, string]> | null = [];

  const render = (id: string, data: string) => term.write(data, () => bridge.ack(id, data.length));

  const offData = bridge.onData((id, data) => {
    if (id === sessionId) render(id, data);
    else if (early) early.push([id, data]);
  });
  const offExit = bridge.onExit((id, info) => {
    if (id !== sessionId) return;
    sessionId = null;
    term.write(`\r\n\x1b[2m[Kabuk sonlandı (çıkış kodu ${info.exitCode})]\x1b[0m\r\n`);
    onStatus('exited', { exitCode: info.exitCode });
  });
  const input = term.onData((data) => {
    const id = sessionId;
    if (!id) return;
    for (let i = 0; i < data.length; i += INPUT_CHUNK_CHARS) bridge.write(id, data.slice(i, i + INPUT_CHUNK_CHARS));
  });
  const resize = term.onResize(({ cols, rows }) => {
    if (sessionId) bridge.resize(sessionId, cols, rows);
  });

  bridge.create({ cwd, cols: term.cols, rows: term.rows }).then(
    (session) => {
      if (disposed) {
        void bridge.kill(session.id); // the tab was closed while the shell was starting
        return;
      }
      sessionId = session.id;
      for (const [id, data] of early ?? []) if (id === session.id) render(id, data);
      early = null;
      // The size may have changed while the shell was starting.
      bridge.resize(session.id, term.cols, term.rows);
      onStatus('running');
    },
    (err: unknown) => {
      early = null;
      if (disposed) return;
      const message = errorMessage(err);
      term.write(`\x1b[31mTerminal başlatılamadı: ${message}\x1b[0m\r\n`);
      onStatus('failed', { error: message });
    }
  );

  return () => {
    disposed = true;
    offData();
    offExit();
    input.dispose();
    resize.dispose();
    if (sessionId) void bridge.kill(sessionId);
    sessionId = null;
  };
}
