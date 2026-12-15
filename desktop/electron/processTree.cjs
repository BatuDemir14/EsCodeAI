// Process-tree helpers for the interactive terminal (ptyManager.cjs): which processes belong to a shell session,
// and how to end them. Kept free of Electron imports so it can be unit tested with plain Node.
const { execFileSync } = require('child_process');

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

/**
 * Windows: the shell and every descendant, by parent pid, from one CIM query. Slow (it starts PowerShell), so it is
 * used only for `pidsOf` (tests, diagnostics); closing a session uses `taskkill /T`, which walks the same tree.
 */
function windowsSessionPids(shellPid, { run = execFileSync } = {}) {
  let listing = '';
  try {
    listing = run(
      'powershell.exe',
      [
        '-NoProfile',
        '-NonInteractive',
        '-Command',
        "Get-CimInstance Win32_Process | ForEach-Object { '{0} {1}' -f $_.ProcessId, $_.ParentProcessId }"
      ],
      { encoding: 'utf8', timeout: 15000, windowsHide: true, stdio: ['ignore', 'pipe', 'ignore'] }
    );
  } catch {
    return [shellPid];
  }
  return descendantsOf(shellPid, listing);
}

/** `pid ppid` lines -> `root` and every process below it. */
function descendantsOf(root, listing) {
  const children = new Map();
  for (const line of String(listing).split(/\r?\n/)) {
    const [pid, ppid] = line.trim().split(/\s+/).map(Number);
    if (!pid || !ppid || pid === ppid) continue;
    if (!children.has(ppid)) children.set(ppid, []);
    children.get(ppid).push(pid);
  }
  const pids = new Set([root]);
  const queue = [root];
  while (queue.length) {
    for (const child of children.get(queue.shift()) || []) {
      if (!pids.has(child)) {
        pids.add(child);
        queue.push(child);
      }
    }
  }
  pids.delete(process.pid);
  return [...pids];
}

/** `taskkill /T /F` arguments for one or more process trees. */
function taskkillArgs(pids) {
  return [...pids.flatMap((pid) => ['/PID', String(pid)]), '/T', '/F'];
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

module.exports = { isAlive, posixSessionPids, windowsSessionPids, descendantsOf, taskkillArgs, signalAll };
