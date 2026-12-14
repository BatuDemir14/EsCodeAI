// Start-up and shutdown of the backend child process. Kept free of Electron imports so it can be unit tested with
// fake processes. `main.cjs` wires it to child_process, the health probe and the error dialog.
const { execFile, execFileSync } = require('child_process');

/** Why the backend could not be started. `retryable` failures may succeed on another port. */
class BackendStartError extends Error {
  constructor(reason, message, { retryable = false } = {}) {
    super(message);
    this.name = 'BackendStartError';
    this.reason = reason;
    this.retryable = retryable;
  }
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

/**
 * Spawns the backend and waits until `/api/health` answers and accepts our token.
 * Rejects with a BackendStartError when the process cannot be spawned, exits early (for example because another
 * program took the port: retryable), answers without accepting our token (someone else is on that port: retryable),
 * or is not healthy within `timeoutMs` (the process is stopped then).
 */
async function startBackend({
  launch,
  env,
  spawn,
  probe,
  stdio = 'ignore',
  timeoutMs = 60000,
  intervalMs = 250,
  wait = sleep,
  now = Date.now
}) {
  let child;
  try {
    child = spawn(launch.command, launch.args, { cwd: launch.cwd, env, stdio, windowsHide: true });
  } catch (err) {
    throw new BackendStartError('spawn-failed', `Backend could not be started: ${messageOf(err)}`);
  }

  let exit = null;
  let spawnError = null;
  child.once('exit', (code, signal) => (exit = { code, signal }));
  child.once('error', (err) => (spawnError = err));

  const deadline = now() + timeoutMs;
  while (now() < deadline) {
    if (spawnError)
      throw new BackendStartError('spawn-failed', `Backend could not be started: ${messageOf(spawnError)}`);
    if (exit) {
      throw new BackendStartError('exited', `Backend exited during start-up (${describeExit(exit)}).`, {
        retryable: true
      });
    }
    const state = await probe();
    if (state.up && state.authorized) return child;
    if (state.up && !state.authorized) {
      await stopBackend(child, { graceMs: 2000 });
      throw new BackendStartError('foreign-backend', 'Another program answered on the backend port.', {
        retryable: true
      });
    }
    await wait(intervalMs);
  }

  await stopBackend(child, { graceMs: 2000 });
  throw new BackendStartError('timeout', `Backend did not become healthy within ${Math.round(timeoutMs / 1000)} s.`);
}

/**
 * Up to `attempts` starts: each with a new port (the preferred one first) and a NEW token, so a token is never
 * reused after a start that something else may have answered. Resolves to { child, url, token }; rejects with the
 * last BackendStartError when no attempt succeeds or a failure is not retryable.
 */
async function startWithRetries({ attempts = 3, pickPort, makeToken, launchFor, start }) {
  let lastError = new BackendStartError('spawn-failed', 'Backend could not be started.');
  for (let attempt = 0; attempt < attempts; attempt++) {
    const port = await pickPort(attempt);
    const url = `http://127.0.0.1:${port}`;
    const token = makeToken();
    const launch = launchFor(url);
    if (!launch) throw new BackendStartError('missing', 'The bundled backend was not found.');
    try {
      const child = await start({ launch, url, token });
      return { child, url, token };
    } catch (err) {
      lastError = err;
      if (!err || !err.retryable) break;
    }
  }
  throw lastError;
}

/**
 * Stops the backend. POSIX: SIGTERM first, so the host shuts down normally and stops the language servers and MCP
 * servers it started, then SIGKILL after `graceMs`. Windows has no SIGTERM: `taskkill /T /F` ends the whole tree.
 * Resolves once the process has exited (or after the forced kill).
 */
function stopBackend(child, { platform = process.platform, graceMs = 5000, runTaskkill = taskkillTree } = {}) {
  if (!child || hasExited(child)) return Promise.resolve();
  return new Promise((resolve) => {
    let timer = null;
    const done = () => {
      if (timer) clearTimeout(timer);
      resolve();
    };
    child.once('exit', done);

    if (platform === 'win32') {
      runTaskkill(child.pid)
        .catch(() => safeKill(child))
        .finally(() => {
          timer = setTimeout(() => {
            safeKill(child);
            done();
          }, graceMs);
        });
      return;
    }

    safeKill(child, 'SIGTERM');
    timer = setTimeout(() => {
      safeKill(child, 'SIGKILL');
      done();
    }, graceMs);
  });
}

/** Last-resort synchronous kill for `process.on('exit')`: no event loop is left to wait on. */
function killBackendNow(child, { platform = process.platform, runTaskkillSync = taskkillTreeSync } = {}) {
  if (!child || hasExited(child)) return;
  if (platform === 'win32') {
    try {
      runTaskkillSync(child.pid);
      return;
    } catch {
      // fall through to a plain kill
    }
  }
  safeKill(child, 'SIGKILL');
}

function hasExited(child) {
  return child.exitCode !== null || child.signalCode !== null;
}

function safeKill(child, signal) {
  try {
    child.kill(signal);
  } catch {
    // already gone
  }
}

function taskkillTree(pid) {
  return new Promise((resolve, reject) => {
    execFile('taskkill', ['/pid', String(pid), '/T', '/F'], { windowsHide: true, timeout: 5000 }, (err) =>
      err ? reject(err) : resolve()
    );
  });
}

function taskkillTreeSync(pid) {
  execFileSync('taskkill', ['/pid', String(pid), '/T', '/F'], { windowsHide: true, timeout: 5000, stdio: 'ignore' });
}

function describeExit({ code, signal }) {
  return signal ? `signal ${signal}` : `exit code ${code}`;
}

function messageOf(err) {
  return err && err.message ? err.message : String(err);
}

module.exports = { BackendStartError, startBackend, startWithRetries, stopBackend, killBackendNow };
