// electron-builder afterPack hook: checks the packaged app before it is signed and wrapped in an installer.
// - the bundled backend exists (and is executable on macOS / Linux): a package without it cannot start;
// - the built UI carries its Content-Security-Policy (csp.mjs);
// - node-pty's spawn-helper is executable (node-pty 1.1.0 ships it without the bit; a signed bundle is read-only).
const fs = require('fs');
const path = require('path');

function resourcesDir(context) {
  const { appOutDir, electronPlatformName, packager } = context;
  if (electronPlatformName === 'darwin' || electronPlatformName === 'mas') {
    return path.join(appOutDir, `${packager.appInfo.productFilename}.app`, 'Contents', 'Resources');
  }
  return path.join(appOutDir, 'resources');
}

function findFiles(dir, name, found = []) {
  if (!fs.existsSync(dir)) return found;
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) findFiles(full, name, found);
    else if (entry.name === name) found.push(full);
  }
  return found;
}

function checkPackagedApp(context) {
  const indexHtml = path.join(context.packager.projectDir, 'dist', 'index.html');
  if (
    !fs.existsSync(indexHtml) ||
    !fs.readFileSync(indexHtml, 'utf8').includes('http-equiv="Content-Security-Policy"')
  ) {
    throw new Error(`${indexHtml} has no Content-Security-Policy. Run "npm run build" first.`);
  }

  const resources = resourcesDir(context);
  const windows = context.electronPlatformName === 'win32';
  const backend = path.join(resources, 'backend', windows ? 'EsCode.Api.exe' : 'EsCode.Api');
  if (!fs.existsSync(backend)) {
    throw new Error(`Bundled backend missing: ${backend}. Run "npm run backend:publish" for this platform first.`);
  }
  if (!windows) fs.chmodSync(backend, 0o755);

  const unpacked = path.join(resources, 'app.asar.unpacked', 'node_modules', 'node-pty');
  for (const helper of findFiles(unpacked, 'spawn-helper')) fs.chmodSync(helper, 0o755);
  return { backend, resources };
}

module.exports = async function afterPack(context) {
  checkPackagedApp(context);
};
module.exports.checkPackagedApp = checkPackagedApp;
