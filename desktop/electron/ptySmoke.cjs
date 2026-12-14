// Manual check that node-pty's native module loads under this Electron version and can run the user's shell:
//   npm run pty:smoke
// It starts Electron's own Node runtime (no window, no app profile, no backend), opens one shell in a temporary
// folder, runs an arithmetic echo, and closes it. Use it after `npm install` on a new platform (Windows, Linux).
const fs = require('fs');
const os = require('os');
const path = require('path');
const { spawnSync } = require('child_process');

if (!process.argv.includes('--child')) {
  const electronBinary = require('electron'); // in plain Node this is the path of the Electron executable
  const run = spawnSync(electronBinary, [__filename, '--child'], {
    stdio: 'inherit',
    env: { ...process.env, ELECTRON_RUN_AS_NODE: '1' }
  });
  process.exit(run.status === null ? 1 : run.status);
}

const { createPtyManager, loadNodePty, isAlive } = require('./ptyManager.cjs');

const loaded = loadNodePty();
const runtime = `Electron ${process.versions.electron} (Node ${process.versions.node}, ${process.platform}-${process.arch})`;
if (!loaded.pty) {
  console.error(`FAIL: node-pty did not load under ${runtime}: ${loaded.error}`);
  process.exit(1);
}

const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'escode-pty-smoke-'));
const manager = createPtyManager({ pty: loaded.pty });
const finish = (code, message) => {
  manager.disposeAll();
  fs.rmSync(dir, { recursive: true, force: true });
  (code === 0 ? console.log : console.error)(message);
  process.exit(code);
};

let output = '';
const session = manager.create({ cwd: dir, cols: 80, rows: 24 });
const timer = setTimeout(
  () => finish(1, `FAIL: no shell output under ${runtime}. Got: ${JSON.stringify(output)}`),
  20000
);
manager.onData((_id, data) => {
  output += data;
  if (!output.includes('smoke-42')) return;
  clearTimeout(timer);
  manager.kill(session.id).then(() => {
    const gone = !isAlive(session.pid);
    finish(gone ? 0 : 1, `${gone ? 'OK' : 'FAIL (shell still alive)'}: ${session.shell} ran in a PTY under ${runtime}`);
  });
});
// `$((40+2))` in a POSIX shell, `$(40+2)` in PowerShell: the echoed input never contains the expected text.
manager.write(session.id, process.platform === 'win32' ? 'echo "smoke-$(40+2)"\r' : 'echo "smoke-$((40+2))"\r');
