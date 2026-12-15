// API part of the launcher smoke test (Start-EsCode.ps1 -SmokeTest, start-escode.sh --smoke-test). The launcher has
// already started the backend with a fresh token and an isolated ESCODE_DATA_DIR and verified its HMAC proof; this
// script exercises the endpoints the desktop app needs first, with no language model and no API key:
// settings, opening a folder whose path has spaces and Turkish characters, writing / reading a UTF-8 file, the file
// tree, a chat session, and one short command through the backend's terminal.
//
//   ESCODE_API_URL=http://127.0.0.1:5188 ESCODE_API_TOKEN=... node scripts/smoke-api.mjs --work-dir <empty dir>
//
// The token is read from the environment only (never the command line) and never printed. Exit code 0 = all passed.
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

/** Folder, file and text names with the characters that break code pages: Turkish dotted / dotless i, ğ, ş, ç. */
export const TURKISH = 'ğüşıöç ĞÜŞİÖÇ';
export const WORKSPACE_NAME = `proje ${TURKISH}`;
export const SUBFOLDER = 'alt klasör';
export const FILE_NAME = 'notlar-ğış.txt';
export const FILE_TEXT = `Merhaba dünya: ${TURKISH}\n`;

/** One short command per shell (PowerShell on Windows, /bin/sh elsewhere) whose output proves it ran. */
export function terminalCommand(platform = process.platform) {
  return platform === 'win32'
    ? `Write-Output ("smoke-" + (40+2)); Write-Output '${TURKISH}'`
    : `echo "smoke-$((40+2))"; echo '${TURKISH}'`;
}

function fail(message) {
  throw new Error(message);
}

async function call(base, token, method, apiPath, body) {
  const res = await fetch(`${base}${apiPath}`, {
    method,
    headers: {
      Authorization: `Bearer ${token}`,
      ...(body === undefined ? {} : { 'Content-Type': 'application/json; charset=utf-8' })
    },
    body: body === undefined ? undefined : JSON.stringify(body),
    signal: AbortSignal.timeout(90000)
  });
  const text = await res.text();
  if (!res.ok) fail(`${method} ${apiPath} -> HTTP ${res.status}: ${text.slice(0, 500)}`);
  return text ? JSON.parse(text) : null;
}

function findNode(node, relativePath) {
  if (!node) return null;
  if (node.relativePath === relativePath) return node;
  for (const child of node.children || []) {
    const found = findNode(child, relativePath);
    if (found) return found;
  }
  return null;
}

export async function runApiSmoke({ base, token, workDir, platform = process.platform, log = console.log }) {
  const q = encodeURIComponent;
  const step = (name) => log(`  ok  ${name}`);

  const health = await call(base, token, 'GET', '/api/health');
  if (health.status !== 'ok' || health.authorized !== true) fail(`health with token: ${JSON.stringify(health)}`);
  step(`health with the token (authorized, version ${health.version})`);

  const settings = await call(base, token, 'GET', '/api/settings');
  if (!settings || typeof settings !== 'object') fail('settings: no object');
  step('settings');

  const workspaceDir = path.join(workDir, WORKSPACE_NAME);
  fs.mkdirSync(path.join(workspaceDir, SUBFOLDER), { recursive: true });
  const workspace = await call(base, token, 'POST', '/api/workspaces/open', { path: workspaceDir });
  if (!workspace.id || !Array.isArray(workspace.roots) || workspace.roots.length !== 1) {
    fail(`workspace open: ${JSON.stringify(workspace)}`);
  }
  step(`workspace opened: ${workspace.roots[0].path}`);

  const relativeFile = `${SUBFOLDER}/${FILE_NAME}`;
  await call(base, token, 'PUT', '/api/workspace/file', {
    workspacePath: workspaceDir,
    path: relativeFile,
    content: FILE_TEXT
  });
  const onDisk = fs.readFileSync(path.join(workspaceDir, SUBFOLDER, FILE_NAME));
  if (onDisk.toString('utf8') !== FILE_TEXT) fail(`file on disk is not the UTF-8 text: ${onDisk.toString('hex')}`);
  if (onDisk[0] === 0xef && onDisk[1] === 0xbb) fail('file was written with a UTF-8 BOM');
  const read = await call(
    base,
    token,
    'GET',
    `/api/workspace/file?workspacePath=${q(workspaceDir)}&path=${q(relativeFile)}`
  );
  if (read.content !== FILE_TEXT) fail(`file read back differs: ${JSON.stringify(read.content)}`);
  step('file written and read back (UTF-8, no BOM)');

  const tree = await call(base, token, 'GET', `/api/workspace/tree?workspacePath=${q(workspaceDir)}`);
  const node = findNode(tree, relativeFile);
  if (!node || node.name !== FILE_NAME || node.isDirectory) {
    fail(`file tree has no "${relativeFile}" (forward slashes): ${JSON.stringify(tree).slice(0, 800)}`);
  }
  step('file tree (relative paths with forward slashes)');

  const title = `Duman testi ${TURKISH}`;
  const session = await call(base, token, 'POST', '/api/chat/sessions', {
    title,
    workspacePath: workspaceDir,
    workspaceId: workspace.id
  });
  const loaded = await call(base, token, 'GET', `/api/chat/sessions/${q(session.id)}`);
  if (loaded.title !== title) fail(`session title differs: ${JSON.stringify(loaded.title)}`);
  step('chat session created and read back');

  const run = await call(base, token, 'POST', '/api/terminal/run', {
    workspacePath: workspaceDir,
    command: terminalCommand(platform),
    timeoutSeconds: 60
  });
  if (run.exitCode !== 0 || run.timedOut) fail(`terminal run failed: ${JSON.stringify(run)}`);
  if (!run.stdOut.includes('smoke-42')) fail(`terminal output: ${JSON.stringify(run.stdOut)}`);
  if (!run.stdOut.includes(TURKISH)) {
    fail(`terminal output is not UTF-8: ${JSON.stringify(run.stdOut)} (expected ${JSON.stringify(TURKISH)})`);
  }
  step('terminal command (exit 0, UTF-8 output)');
}

async function main() {
  const args = process.argv.slice(2);
  const index = args.indexOf('--work-dir');
  const workDir = index >= 0 ? path.resolve(args[index + 1]) : null;
  const base = (process.env.ESCODE_API_URL || '').replace(/\/+$/, '');
  const token = process.env.ESCODE_API_TOKEN || '';
  delete process.env.ESCODE_API_TOKEN;
  if (!workDir || !fs.existsSync(workDir)) fail('--work-dir must name an existing folder');
  if (!/^http:\/\/127\.0\.0\.1:\d+$/.test(base)) fail(`ESCODE_API_URL must be http://127.0.0.1:<port>, got ${base}`);
  if (token.length < 32) fail('ESCODE_API_TOKEN is missing');
  await runApiSmoke({ base, token, workDir });
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  main().catch((err) => {
    console.error(`[smoke-api] ${err.message}`);
    process.exit(1);
  });
}
