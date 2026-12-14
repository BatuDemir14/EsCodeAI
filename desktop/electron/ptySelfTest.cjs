// Terminal check for the packaged smoke test (scripts/smoke-packaged.mjs --check-pty): inside the real packaged
// main process, open one shell session, run a command, start a long-running program, close the session and check
// that the whole process tree is gone. Runs only when the smoke test asks for it (ESCODE_LAUNCH_INFO_FILE and
// ESCODE_SMOKE_PTY=1). Kept free of Electron imports so it can be unit tested.
const { execFileSync } = require('child_process');
const { isAlive } = require('./processTree.cjs');

const COMMANDS = {
  win32: { marker: 'Write-Output ("pty-" + (40+2))\r', longRunning: 'ping -n 120 127.0.0.1\r' },
  posix: { marker: 'echo "pty-$((40+2))"\r', longRunning: 'sleep 120\r' }
};

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function waitFor(check, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const value = check();
    if (value) return value;
    if (Date.now() > deadline) return null;
    await sleep(100);
  }
}

/** Diagnostics for a failed run: state of the session's processes (POSIX `ps`). */
function describeProcesses(pids, platform) {
  if (!pids.length) return 'none alive';
  try {
    if (platform === 'win32') {
      const filter = pids.map((pid) => `ProcessId=${Number(pid)}`).join(' or ');
      const script = `Get-CimInstance Win32_Process -Filter '${filter}' | ForEach-Object { '{0} {1} {2}' -f $_.ProcessId, $_.ParentProcessId, $_.CommandLine }`;
      return execFileSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', script], {
        encoding: 'utf8',
        timeout: 15000,
        windowsHide: true
      })
        .trim()
        .replace(/\s*\n\s*/g, ' | ');
    }
    return execFileSync('ps', ['-o', 'pid=,ppid=,stat=,wchan=,args=', '-p', pids.join(',')], {
      encoding: 'utf8',
      timeout: 3000
    })
      .trim()
      .replace(/\s*\n\s*/g, ' | ');
  } catch {
    return pids.join(', ');
  }
}

/**
 * Resolves to `{ ok, shell, pids, error }`; never rejects. `manager` is a createPtyManager() result or null.
 */
async function runPtySelfTest(manager, { cwd, platform = process.platform, timeoutMs = 30000 } = {}) {
  if (!manager) return { ok: false, error: 'node-pty is not available' };
  const commands = platform === 'win32' ? COMMANDS.win32 : COMMANDS.posix;
  let output = '';
  let session = null;
  const offData = manager.onData((id, data) => {
    if (session && id === session.id) output += data;
  });
  try {
    session = manager.create({ cwd, cols: 200, rows: 30 });
    manager.write(session.id, commands.marker);
    if (!(await waitFor(() => output.includes('pty-42'), timeoutMs))) {
      const state = describeProcesses(manager.pidsOf(session.id), platform);
      return {
        ok: false,
        shell: session.shell,
        error: `no command output: ${JSON.stringify(output.slice(-300))}; processes: ${state}`
      };
    }

    manager.write(session.id, commands.longRunning);
    const pids = await waitFor(() => {
      const all = manager.pidsOf(session.id);
      return all.length > 1 ? all : null;
    }, timeoutMs);
    if (!pids) return { ok: false, shell: session.shell, error: 'the long-running program did not start' };

    await manager.kill(session.id);
    const gone = await waitFor(() => pids.every((pid) => !isAlive(pid)), 10000);
    if (!gone) {
      return { ok: false, shell: session.shell, pids, error: `still running: ${pids.filter(isAlive).join(', ')}` };
    }
    return { ok: true, shell: session.shell, pids };
  } catch (err) {
    return { ok: false, error: err && err.message ? err.message : String(err) };
  } finally {
    offData();
    if (session && manager.has(session.id)) manager.disposeAll();
  }
}

module.exports = { runPtySelfTest };
