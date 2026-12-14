// Smoke test of a packaged app (issue #19): start it with a throw-away data directory, wait until its bundled
// backend answers /api/health with 200 and the main process reports that the backend proved it holds the session
// token, check that the page loaded without CSP violations, quit it and verify that no backend process is left.
//
//   node scripts/smoke-packaged.mjs --app "release/mac-arm64/EsCode AI IDE.app/Contents/MacOS/EsCode AI IDE"
//   node scripts/smoke-packaged.mjs --app release/linux-unpacked/escode-ai-ide [--occupy-preferred-port]
//
// --occupy-preferred-port: when 5188 is free, a recording HTTP server holds it during the run; the app must then
// choose another port, and the server must never receive a request carrying the session token.
// The user's real data directory is never used: ESCODE_DATA_DIR points into a new temp directory that is deleted
// afterwards, and update checks are off (ESCODE_DISABLE_UPDATES=1).
import { spawn, execFileSync } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';

const args = process.argv.slice(2);
const appIndex = args.indexOf('--app');
const executable = appIndex >= 0 ? path.resolve(args[appIndex + 1]) : null;
const occupy = args.includes('--occupy-preferred-port');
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

/** Processes whose command line contains `needle` (POSIX only; Windows relies on the pid check). */
function processesMatching(needle) {
  if (process.platform === 'win32') return [];
  try {
    return execFileSync('ps', ['-axo', 'pid=,command='], { encoding: 'utf8' })
      .split('\n')
      .filter((line) => line.includes(needle) && !line.includes('smoke-packaged'));
  } catch {
    return [];
  }
}

async function main() {
  if (!executable || !fs.existsSync(executable)) fail(`--app must name the packaged executable (got ${executable})`);
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'escode-smoke-'));
  const dataDir = path.join(root, 'data');
  const infoFile = path.join(root, 'launch-info.json');
  const blocker = occupy ? await occupyPreferredPort() : null;
  if (occupy && !blocker) console.log('5188 is in use by another program; the app has to avoid it anyway.');

  const env = {
    ...process.env,
    ESCODE_DATA_DIR: dataDir,
    ESCODE_LAUNCH_INFO_FILE: infoFile,
    ESCODE_DISABLE_UPDATES: '1'
  };
  delete env.ESCODE_API_TOKEN;
  delete env.ESCODE_API_URL;
  delete env.ELECTRON_RUN_AS_NODE;

  // Never the user's login Keychain: Chromium's "<App> Safe Storage" key goes to a mock keychain (the app also adds
  // this switch itself whenever ESCODE_DATA_DIR is set).
  const switches = process.platform === 'darwin' ? ['--use-mock-keychain'] : [];
  const app = spawn(executable, switches, { env, stdio: 'ignore' });
  let exited = false;
  app.once('exit', () => (exited = true));
  let info = null;
  try {
    const deadline = Date.now() + TIMEOUT_MS;
    while (Date.now() < deadline) {
      if (exited) fail('The app exited during start-up.');
      if (fs.existsSync(infoFile)) {
        info = JSON.parse(fs.readFileSync(infoFile, 'utf8'));
        if (info.pageLoaded !== undefined) break;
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
    info = JSON.parse(fs.readFileSync(infoFile, 'utf8'));
    if (info.cspViolations && info.cspViolations.length) fail(`CSP violations: ${info.cspViolations.join(' | ')}`);
    if (blocker) {
      if (new URL(info.backendUrl).port === '5188') fail('The app used 5188 although it was taken.');
      if (blocker.seen.some((h) => h.authorization)) fail('The session token was sent to the program on 5188.');
      console.log(
        `5188 was taken: the app chose ${new URL(info.backendUrl).port}; ${blocker.seen.length} request(s) reached 5188, none with a token.`
      );
    }
    console.log('Health 200, token proven, page loaded, no CSP violations.');
  } finally {
    if (!exited) {
      app.kill('SIGTERM');
      for (let i = 0; i < 60 && !exited; i++) await sleep(250);
      if (!exited) {
        app.kill('SIGKILL');
        console.error('The app did not quit within 15 s of SIGTERM.');
        process.exitCode = 1;
      }
    }
    if (blocker) blocker.server.close();
  }

  await sleep(500);
  const backendDir = path.resolve(path.dirname(executable), '..', 'Resources', 'backend');
  if (info && info.backendPid && isAlive(info.backendPid)) fail(`Backend pid ${info.backendPid} is still running.`);
  const leftovers = processesMatching(process.platform === 'darwin' ? backendDir : 'resources/backend/EsCode.Api');
  if (leftovers.length) fail(`Processes left behind:\n${leftovers.join('\n')}`);
  console.log('App quit; no backend process left.');
  fs.rmSync(root, { recursive: true, force: true });
}

main().catch((err) => {
  console.error(`[smoke-packaged] ${err.message}`);
  process.exit(1);
});
