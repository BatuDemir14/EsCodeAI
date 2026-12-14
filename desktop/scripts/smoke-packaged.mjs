// Smoke test of a packaged app (issue #19): start it with a throw-away data directory, wait until its bundled
// backend answers /api/health with 200 and the main process reports that the backend proved it holds the session
// token, check that the page loaded without CSP violations, quit it and verify that no backend process is left.
//
//   node scripts/smoke-packaged.mjs --app "release/mac-arm64/EsCode AI IDE.app/Contents/MacOS/EsCode AI IDE"
//   node scripts/smoke-packaged.mjs --app release/linux-unpacked/escode-ai-ide [--occupy-preferred-port]
//   node scripts/smoke-packaged.mjs --app "release/win-unpacked/EsCode AI IDE.exe" --occupy-preferred-port --check-pty
//   node scripts/smoke-packaged.mjs --launcher ../Start-EsCode.ps1 --check-pty
//
// --launcher: instead of a package, the source-checkout start the team uses: Start-EsCode.ps1 (Windows PowerShell
// 5.1) or start-escode.sh builds what is missing, starts the backend on 5188 and opens Electron from node_modules.
// The window is closed like a user closes it; the launcher must then exit and stop the backend it started.
//
// --occupy-preferred-port: when 5188 is free, a recording HTTP server holds it during the run; the app must then
// choose another port, and the server must never receive a request carrying the session token.
// --check-pty: the app also opens one terminal session inside its main process (electron/ptySelfTest.cjs), runs a
// command and a long-running program, closes it and reports whether the whole process tree is gone.
// The page must have received the session token from the main process (tokenServed), not just loaded.
// Quitting: SIGTERM on macOS / Linux; on Windows `taskkill` without /F, which closes the window like a user does.
// The user's real data directory is never used: ESCODE_DATA_DIR points into a new temp directory (its name has a space
// and Turkish characters) that is deleted afterwards; Electron's profile follows it (<data>/desktop), and update
// checks are off (ESCODE_DISABLE_UPDATES=1).
import { spawn, execFileSync } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';

const args = process.argv.slice(2);
const appIndex = args.indexOf('--app');
const executable = appIndex >= 0 ? path.resolve(args[appIndex + 1]) : null;
const launcherIndex = args.indexOf('--launcher');
const launcher = launcherIndex >= 0 ? path.resolve(args[launcherIndex + 1]) : null;
const occupy = args.includes('--occupy-preferred-port');
const checkPty = args.includes('--check-pty');
const isWindows = process.platform === 'win32';
const TIMEOUT_MS = Number(process.env.ESCODE_SMOKE_TIMEOUT_MS || 90000);

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
function fail(message) {
  throw new Error(message);
}

function isAlive(pid) {
  try {
    process.kill(pid, 0);
    return true;
  } catch (err) {
    return err.code === 'EPERM';
  }
}

function getJson(url) {
  return new Promise((resolve, reject) => {
    const req = http.get(url, (res) => {
      let body = '';
      res.on('data', (c) => (body += c));
      res.on('end', () => resolve({ status: res.statusCode, body }));
    });
    req.on('error', reject);
    req.setTimeout(3000, () => req.destroy(new Error('timeout')));
  });
}

/** A server on 127.0.0.1:5188 that records request headers, or null when the port is in use. */
function occupyPreferredPort() {
  const seen = [];
  const server = http.createServer((req, res) => {
    seen.push(req.headers);
    res.end('{}');
  });
  return new Promise((resolve) => {
    server.once('error', () => resolve(null));
    server.listen({ port: 5188, host: '127.0.0.1', exclusive: true }, () => resolve({ server, seen }));
  });
}

/** Windows: running processes whose executable lies in one of `dirs` (e.g. the unpacked app, which holds the backend). */
function windowsProcessesIn(dirs) {
  const script =
    'Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath } | ' +
    "ForEach-Object { '{0}|{1}' -f $_.ProcessId, $_.ExecutablePath }";
  const prefixes = dirs.map((dir) => `${path.resolve(dir).toLowerCase()}${path.sep}`);
  const out = execFileSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', script], {
    encoding: 'utf8',
    windowsHide: true
  });
  return out
    .split(/\r?\n/)
    .filter((line) => line.includes('|'))
    .filter((line) => {
      const exe = line.slice(line.indexOf('|') + 1).toLowerCase();
      return prefixes.some((prefix) => exe.startsWith(prefix));
    });
}

/** Processes whose command line contains `needle` (POSIX), or whose executable is inside the app folder (Windows). */
function processesMatching(needle) {
  if (isWindows) return windowsProcessesIn(needle);
  try {
    return execFileSync('ps', ['-axo', 'pid=,command='], { encoding: 'utf8' })
      .split('\n')
      .filter((line) => line.includes(needle) && !line.includes('smoke-packaged'));
  } catch {
    return [];
  }
}

async function main() {
  if (launcher ? !fs.existsSync(launcher) : !executable || !fs.existsSync(executable)) {
    fail(`--app must name the packaged executable or --launcher a start script (got ${executable || launcher})`);
  }
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'escode smoke ğüşİ-'));
  const dataDir = path.join(root, 'data');
  const infoFile = path.join(root, 'launch-info.json');
  const blocker = occupy ? await occupyPreferredPort() : null;
  if (occupy && !blocker) console.log('5188 is in use by another program; the app has to avoid it anyway.');

  const env = {
    ...process.env,
    ESCODE_DATA_DIR: dataDir,
    ESCODE_LAUNCH_INFO_FILE: infoFile,
    ESCODE_DISABLE_UPDATES: '1',
    ...(checkPty ? { ESCODE_SMOKE_PTY: '1' } : {})
  };
  delete env.ESCODE_API_TOKEN;
  delete env.ESCODE_API_URL;
  delete env.ELECTRON_RUN_AS_NODE;

  // Never the user's login Keychain: Chromium's "<App> Safe Storage" key goes to a mock keychain (the app also adds
  // this switch itself whenever ESCODE_DATA_DIR is set).
  const switches = process.platform === 'darwin' ? ['--use-mock-keychain'] : [];
  const app = launcher ? startLauncher(launcher, env) : spawn(executable, switches, { env, stdio: 'ignore' });
  let exited = false;
  app.once('exit', () => (exited = true));
  let info = null;
  try {
    const deadline = Date.now() + TIMEOUT_MS;
    while (Date.now() < deadline) {
      if (exited) fail(`The ${launcher ? 'launcher' : 'app'} exited during start-up.`);
      if (fs.existsSync(infoFile)) {
        info = readInfo(infoFile) || info;
        if (info && info.pageLoaded !== undefined) break;
      }
      await sleep(250);
    }
    if (!info || info.pageLoaded === undefined) fail('The app did not report a loaded window in time.');
    console.log(`Backend: ${info.backendUrl} (pid ${info.backendPid}), version ${info.version}`);

    const health = await getJson(`${info.backendUrl}/api/health`);
    if (health.status !== 200) fail(`/api/health returned ${health.status}`);
    if (info.authorized !== true) fail('The backend did not prove that it holds the session token.');
    if (info.pageLoaded !== true) fail(`The page did not load: ${info.loadError || 'unknown'}`);
    await sleep(2000); // give lazy chunks a moment to report CSP violations
    info = (await waitForInfo(infoFile, (i) => i.tokenServed === true && (!checkPty || i.pty))) || readInfo(infoFile);
    if (info.cspViolations && info.cspViolations.length) fail(`CSP violations: ${info.cspViolations.join(' | ')}`);
    if (info.tokenServed !== true) fail('The page never received the session token from the main process.');
    if (checkPty) {
      if (!info.pty) fail('The terminal self-test did not report.');
      if (!info.pty.ok) fail(`Terminal self-test failed: ${info.pty.error}`);
      console.log(`Terminal: ${info.pty.shell} ran a command; ${info.pty.pids.length} process(es) ended on close.`);
    }
    if (blocker && !launcher) {
      if (new URL(info.backendUrl).port === '5188') fail('The app used 5188 although it was taken.');
      if (blocker.seen.some((h) => h.authorization)) fail('The session token was sent to the program on 5188.');
      console.log(
        `5188 was taken: the app chose ${new URL(info.backendUrl).port}; ${blocker.seen.length} request(s) reached 5188, none with a token.`
      );
    }
    console.log('Health 200, token proven and handed to the page, page loaded, no CSP violations.');
  } finally {
    if (!exited) {
      // The launcher itself has no window: the Electron app it started is closed, and the launcher must follow.
      const pid = launcher ? info && info.appPid : app.pid;
      if (pid) requestQuit(pid);
      for (let i = 0; i < (launcher ? 120 : 60) && !exited; i++) await sleep(250);
      if (!exited) {
        if (pid) forceQuit(pid);
        forceQuit(app.pid);
        console.error(
          `The ${launcher ? 'launcher' : 'app'} did not exit within the time limit after the quit request.`
        );
        process.exitCode = 1;
      }
    }
    if (blocker) blocker.server.close();
  }

  // The app stops its backend before it exits (ParentProcessWatcher's 2 s poll would be too late for this check).
  for (let i = 0; i < 4 && info && info.backendPid && isAlive(info.backendPid); i++) await sleep(250);
  const backendDir = executable && path.resolve(path.dirname(executable), '..', 'Resources', 'backend');
  if (info && info.backendPid && isAlive(info.backendPid)) fail(`Backend pid ${info.backendPid} is still running.`);
  if (launcher && info && info.backendUrl) {
    const still = await getJson(`${info.backendUrl}/api/health`).catch(() => null);
    if (still) fail(`The backend on ${info.backendUrl} still answers after the launcher exited.`);
  }
  const repo = launcher ? path.dirname(launcher) : null;
  const needle = launcher
    ? isWindows
      ? [path.join(repo, 'backend'), path.join(repo, 'desktop', 'node_modules', 'electron', 'dist')]
      : path.join(repo, 'backend', 'EsCode.Api')
    : isWindows
      ? [path.dirname(executable)]
      : process.platform === 'darwin'
        ? backendDir
        : 'resources/backend/EsCode.Api';
  let leftovers = processesMatching(needle);
  // Chromium helper processes (GPU, renderer) can take a moment to go after the main process.
  for (let i = 0; i < 12 && leftovers.length; i++) {
    await sleep(250);
    leftovers = processesMatching(needle);
  }
  if (leftovers.length) fail(`Processes left behind:\n${leftovers.join('\n')}`);
  console.log('App quit; no backend process left.');
  // Nothing may keep a file of the data folder open once the app is gone (Windows refuses to delete it then).
  fs.rmSync(root, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 });
}

function readInfo(file) {
  try {
    return JSON.parse(fs.readFileSync(file, 'utf8'));
  } catch {
    return null; // being rewritten right now
  }
}

async function waitForInfo(file, done, timeoutMs = 60000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const current = readInfo(file);
    if (current && done(current)) return current;
    await sleep(250);
  }
  return null;
}

/** The source-checkout launcher, with the same environment. Its output goes to ours (CI log). */
function startLauncher(script, env) {
  const options = { env, cwd: path.dirname(script), stdio: ['ignore', 'inherit', 'inherit'] };
  return isWindows
    ? spawn('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script], options)
    : spawn('bash', [script], options);
}

/** A user's quit: SIGTERM on macOS / Linux; on Windows taskkill without /F sends WM_CLOSE to the app's window. */
function requestQuit(pid) {
  try {
    if (!isWindows) process.kill(pid, 'SIGTERM');
    else execFileSync('taskkill', ['/PID', String(pid)], { stdio: 'ignore', windowsHide: true });
  } catch {
    // reported as "did not quit" below
  }
}

function forceQuit(pid) {
  try {
    if (!isWindows) process.kill(pid, 'SIGKILL');
    else execFileSync('taskkill', ['/PID', String(pid), '/T', '/F'], { stdio: 'ignore', windowsHide: true });
  } catch {
    // already gone
  }
}

main().catch((err) => {
  console.error(`[smoke-packaged] ${err.message}`);
  process.exit(1);
});
