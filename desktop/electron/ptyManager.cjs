// Interactive shell sessions (PTY) for the human user's terminal panel. Runs in the Electron main process.
// Kept free of Electron imports so it can be unit tested with plain Node.
//
// This is deliberately separate from the agent's `run_terminal` tool: that one lives in the backend and goes
// through the command safety analyser and the approval policy. Nothing here is reachable from the backend.
const crypto = require('crypto');
const fs = require('fs');
const path = require('path');
const { execFileSync, execFile } = require('child_process');

const DEFAULTS = {
  /** Concurrent sessions per launch. */
  maxSessions: 8,
  /** Characters accepted by one write() call. */
  maxInputChars: 64 * 1024,
  /** Output not yet acknowledged by the renderer: above `high` the shell is paused, below `low` resumed. */
  highWatermarkChars: 1024 * 1024,
  lowWatermarkChars: 128 * 1024,
  /** Time between the polite hang-up and the forced kill when a session is closed. */
  killGraceMs: 400
};

const SECRET_ENV_PATTERN = /^(VITE_)?ESCODE_.*(TOKEN|SECRET|KEY)/i;

/** The shell's environment: ours without the API session token (or anything shaped like an EsCode secret). */
function sanitizeEnv(env) {
  const clean = {};
  for (const [name, value] of Object.entries(env)) {
    if (value === undefined || SECRET_ENV_PATTERN.test(name)) continue;
    // Would make any `electron` binary started from the terminal behave as plain Node.
    if (name === 'ELECTRON_RUN_AS_NODE') continue;
    clean[name] = String(value);
  }
  clean.TERM = 'xterm-256color';
  clean.COLORTERM = 'truecolor';
  clean.TERM_PROGRAM = 'EsCode';
  return clean;
}

/** The user's shell. Never chosen by the renderer. Windows: PowerShell; elsewhere `$SHELL`, then a system shell. */
function resolveShell({ platform = process.platform, env = process.env, exists = fs.existsSync } = {}) {
  if (platform === 'win32') return { file: 'powershell.exe', args: ['-NoLogo'] };
  const candidates = [env.SHELL, platform === 'darwin' ? '/bin/zsh' : '/bin/bash', '/bin/bash', '/bin/sh'];
  const file = candidates.find((c) => typeof c === 'string' && path.posix.isAbsolute(c) && exists(c)) || '/bin/sh';
  // A macOS app started from Finder has a minimal PATH; a login shell reads the user's profile.
  return { file, args: platform === 'darwin' ? ['-l'] : [] };
}

/**
 * Loads node-pty. Returns `{ pty }` or `{ error }`: the native module is an optional dependency, so a machine
 * without a prebuilt binary or a compiler still gets the app (with the single-command terminal).
 */
function loadNodePty(requireFn = require) {
  try {
    const pty = requireFn('node-pty');
    ensureSpawnHelperExecutable(requireFn);
    return { pty };
  } catch (err) {
    return { error: err && err.message ? err.message : String(err) };
  }
}

/** node-pty 1.1.0 ships its macOS `spawn-helper` without the executable bit; every spawn fails until it is set. */
function ensureSpawnHelperExecutable(requireFn) {
  if (process.platform === 'win32') return;
  let root;
  try {
    root = path.dirname(requireFn.resolve('node-pty/package.json'));
  } catch {
    return;
  }
  // In a packaged app the helper is unpacked next to app.asar (see electron-builder.config.cjs: asarUnpack); the
  // build already sets its executable bit there (scripts/afterPack.cjs), and a signed bundle is read-only anyway.
  root = root.replace(`app.asar${path.sep}`, `app.asar.unpacked${path.sep}`);
  const candidates = [
    path.join(root, 'build', 'Release', 'spawn-helper'),
    path.join(root, 'prebuilds', `${process.platform}-${process.arch}`, 'spawn-helper')
  ];
  for (const helper of candidates) {
    try {
      const mode = fs.statSync(helper).mode;
      if ((mode & 0o111) !== 0o111) fs.chmodSync(helper, mode | 0o755);
    } catch {
      // not present for this platform / layout
    }
  }
}

function clampInt(value, min, max, fallback) {
  const n = Number.isFinite(value) ? Math.floor(value) : fallback;
  return Math.min(max, Math.max(min, n));
}

function isAlive(pid) {
  try {
    process.kill(pid, 0);
    return true;
  } catch (err) {
    return err.code === 'EPERM';
  }
}

function runPs(args) {
  try {
    return execFileSync('ps', args, { encoding: 'utf8', timeout: 3000, stdio: ['ignore', 'pipe', 'ignore'] });
  } catch (err) {
    // `ps -t` exits non-zero when nothing matches.
    return (err && typeof err.stdout === 'string' && err.stdout) || '';
  }
}

/**
 * Every process that belongs to a POSIX session: the shell's descendants (by parent pid) plus everything whose
 * controlling terminal is the session's pty (catches children that were re-parented after their parent exited).
 */
function posixSessionPids(shellPid, ptsName) {
  const pids = new Set([shellPid]);
  const children = new Map();
  for (const line of runPs(['-A', '-o', 'pid=,ppid=']).split('\n')) {
    const [pid, ppid] = line.trim().split(/\s+/).map(Number);
    if (!pid || !ppid) continue;
    if (!children.has(ppid)) children.set(ppid, []);
    children.get(ppid).push(pid);
  }
  const queue = [shellPid];
  while (queue.length) {
    for (const child of children.get(queue.shift()) || []) {
      if (!pids.has(child)) {
        pids.add(child);
        queue.push(child);
      }
    }
  }
  const tty = typeof ptsName === 'string' && ptsName.startsWith('/dev/') ? ptsName.slice('/dev/'.length) : '';
  if (/^[A-Za-z0-9/]+$/.test(tty)) {
    for (const line of runPs(['-t', tty, '-o', 'pid=']).split('\n')) {
      const pid = Number(line.trim());
      if (pid) pids.add(pid);
    }
  }
  pids.delete(process.pid);
  return [...pids];
}

function signalAll(pids, signal) {
  for (const pid of pids) {
    try {
      process.kill(pid, signal);
    } catch {
      // already gone
    }
  }
}

/**
 * @param {{ pty: { spawn: Function }, platform?: string, env?: Record<string, string | undefined> }} options
 * `pty` is the node-pty module (injected so tests can run without Electron).
 */
function createPtyManager(options) {
  const { pty, platform = process.platform, env = process.env } = options;
  const limits = { ...DEFAULTS, ...options };
  const sessions = new Map();
  const listeners = { data: new Set(), exit: new Set() };
  const emit = (type, ...args) => {
    for (const listener of listeners[type]) listener(...args);
  };

  function sessionPids(session) {
    if (platform === 'win32') return [session.pid];
    return posixSessionPids(session.pid, session.proc.ptsName || session.proc._pty);
  }

  function forget(session) {
    if (session.killTimer) clearTimeout(session.killTimer);
    sessions.delete(session.id);
  }

  /** Stops everything in the session right now. Synchronous, so it is safe while the app is quitting. */
  function forceKill(session, knownPids = []) {
    if (platform === 'win32') {
      try {
        session.proc.kill();
      } catch {}
      // node-pty ends the console's process list; taskkill is a second pass over the process tree.
      try {
        execFile('taskkill', ['/PID', String(session.pid), '/T', '/F'], { windowsHide: true }, () => {});
      } catch {}
      return;
    }
    const pids = new Set([...knownPids.filter(isAlive), ...sessionPids(session).filter(isAlive)]);
    signalAll(pids, 'SIGKILL');
    try {
      session.proc.kill('SIGKILL');
    } catch {}
  }

  return {
    limits,

    /** Starts the user's shell in `cwd` (the caller has already checked that `cwd` is an allowed folder). */
    create({ cwd, cols, rows }) {
      if (sessions.size >= limits.maxSessions) {
        throw new Error(`Terminal limit reached (${limits.maxSessions}). Close a terminal first.`);
      }
      if (typeof cwd !== 'string' || !cwd) throw new Error('A working directory is required.');
      const shell = resolveShell({ platform, env });
      const proc = pty.spawn(shell.file, shell.args, {
        name: 'xterm-256color',
        cols: clampInt(cols, 2, 500, 80),
        rows: clampInt(rows, 1, 300, 24),
        cwd,
        env: sanitizeEnv(env)
      });
      const session = {
        // Unguessable handle; the pid is never used to address a session.
        id: crypto.randomBytes(16).toString('hex'),
        pid: proc.pid,
        proc,
        unacked: 0,
        paused: false,
        closing: false,
        killTimer: null
      };
      sessions.set(session.id, session);

      proc.onData((data) => {
        session.unacked += data.length;
        if (!session.paused && session.unacked > limits.highWatermarkChars) {
          session.paused = true;
          proc.pause();
        }
        emit('data', session.id, data);
      });
      proc.onExit(({ exitCode, signal }) => {
        // The shell is gone; anything it left behind on this terminal goes with it.
        if (platform !== 'win32' && !session.closing) signalAll(sessionPids(session).filter(isAlive), 'SIGHUP');
        if (!session.closing) forget(session);
        emit('exit', session.id, { exitCode, signal: signal || 0 });
      });
      return { id: session.id, pid: session.pid, shell: path.basename(shell.file) };
    },

    /** Sends keystrokes to the shell. Returns false for an unknown session or an oversized / non-text payload. */
    write(id, data) {
      const session = sessions.get(id);
      if (!session || session.closing || typeof data !== 'string') return false;
      if (data.length === 0 || data.length > limits.maxInputChars) return false;
      session.proc.write(data);
      return true;
    },

    resize(id, cols, rows) {
      const session = sessions.get(id);
      if (!session || session.closing) return false;
      try {
        session.proc.resize(clampInt(cols, 2, 500, 80), clampInt(rows, 1, 300, 24));
        return true;
      } catch {
        return false; // the shell exited between the check and the call
      }
    },

    /** The renderer confirms it has rendered `chars` of output; resumes a shell that was paused for being ahead. */
    ack(id, chars) {
      const session = sessions.get(id);
      if (!session || !Number.isFinite(chars) || chars <= 0) return false;
      session.unacked = Math.max(0, session.unacked - Math.floor(chars));
      if (session.paused && session.unacked < limits.lowWatermarkChars) {
        session.paused = false;
        session.proc.resume();
      }
      return true;
    },

    /**
     * Closes a session: hang-up to the whole process tree (what closing a terminal window does), then a forced
     * kill of whatever is still alive after `killGraceMs`. Resolves when the tree is gone.
     */
    kill(id) {
      const session = sessions.get(id);
      if (!session) return Promise.resolve(false);
      if (session.closing) return session.closed;
      session.closing = true;
      if (platform === 'win32') {
        forceKill(session);
        forget(session);
        session.closed = Promise.resolve(true);
        return session.closed;
      }
      const pids = sessionPids(session);
      signalAll(pids, 'SIGHUP');
      session.closed = new Promise((resolve) => {
        session.killTimer = setTimeout(() => {
          session.killTimer = null;
          forceKill(session, pids);
          forget(session);
          resolve(true);
        }, limits.killGraceMs);
      });
      return session.closed;
    },

    /** Graceful close of every session (used before the app quits). */
    closeAll() {
      return Promise.all([...sessions.keys()].map((id) => this.kill(id)));
    },

    /** Kills every session and its whole process tree immediately. Synchronous. */
    disposeAll() {
      for (const session of [...sessions.values()]) {
        session.closing = true;
        forceKill(session);
        forget(session);
      }
    },

    has: (id) => sessions.has(id),
    count: () => sessions.size,
    /** Every live process of a session (shell and descendants). For tests and diagnostics. */
    pidsOf(id) {
      const session = sessions.get(id);
      return session ? sessionPids(session).filter(isAlive) : [];
    },

    onData(listener) {
      listeners.data.add(listener);
      return () => listeners.data.delete(listener);
    },
    onExit(listener) {
      listeners.exit.add(listener);
      return () => listeners.exit.delete(listener);
    }
  };
}

module.exports = { DEFAULTS, createPtyManager, loadNodePty, resolveShell, sanitizeEnv, isAlive };
