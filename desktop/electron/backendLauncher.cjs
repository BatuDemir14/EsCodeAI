const fs = require('fs');
const os = require('os');
const path = require('path');

/**
 * Finds the `dotnet` host. Apps started from Finder / a desktop launcher get a minimal PATH, so the
 * usual install locations (including a user-local SDK in ~/.dotnet) are checked as well.
 * Returns `{ command, dotnetRoot }`; `dotnetRoot` is set when the host was found outside PATH.
 */
function findDotnet({ platform, env, homeDir, exists }) {
  const p = platform === 'win32' ? path.win32 : path.posix;
  const exe = platform === 'win32' ? 'dotnet.exe' : 'dotnet';

  const onPath = (env.PATH || env.Path || '')
    .split(p.delimiter)
    .filter(Boolean)
    .some((dir) => exists(p.join(dir, exe)));
  if (onPath) return { command: 'dotnet', dotnetRoot: null };

  const roots = [env.DOTNET_ROOT, homeDir && p.join(homeDir, '.dotnet')];
  if (platform === 'darwin') roots.push('/usr/local/share/dotnet', '/opt/homebrew/opt/dotnet/libexec');
  if (platform === 'linux') roots.push('/usr/share/dotnet', '/usr/lib/dotnet', '/usr/local/share/dotnet');

  for (const root of roots.filter(Boolean)) {
    const candidate = p.join(root, exe);
    if (exists(candidate)) return { command: candidate, dotnetRoot: root };
  }
  return { command: 'dotnet', dotnetRoot: null };
}

/**
 * Decides how to start the backend from a source checkout.
 * Windows runs the built `EsCode.Api.exe`; macOS and Linux run `EsCode.Api.dll` through `dotnet`.
 * Without a build, every platform falls back to `dotnet run`. Returns null when there is no backend.
 */
function resolveBackendCommand({
  backendRoot,
  backendUrl,
  platform = process.platform,
  env = process.env,
  homeDir = os.homedir(),
  exists = fs.existsSync
}) {
  const p = platform === 'win32' ? path.win32 : path.posix;
  const buildDir = p.join(backendRoot, 'bin', 'Debug', 'net10.0');
  const builtExe = p.join(buildDir, 'EsCode.Api.exe');
  const builtDll = p.join(buildDir, 'EsCode.Api.dll');
  const project = p.join(backendRoot, 'EsCode.Api.csproj');

  if (platform === 'win32' && exists(builtExe)) {
    return { command: builtExe, args: ['--urls', backendUrl], env: {} };
  }

  const hasDll = platform !== 'win32' && exists(builtDll);
  if (!hasDll && !exists(project)) return null;

  const dotnet = findDotnet({ platform, env, homeDir, exists });
  return {
    command: dotnet.command,
    args: hasDll ? [builtDll, '--urls', backendUrl] : ['run', '--project', project, '--urls', backendUrl],
    env: dotnet.dotnetRoot ? { DOTNET_ROOT: dotnet.dotnetRoot } : {}
  };
}

/** File name of the self-contained backend that a packaged app carries in `resources/backend`. */
function packagedBackendFileName(platform = process.platform) {
  return platform === 'win32' ? 'EsCode.Api.exe' : 'EsCode.Api';
}

/**
 * The bundled backend of a packaged app: `<resources>/backend/EsCode.Api[.exe]`, a self-contained build that needs
 * no .NET on the machine. Its working directory is that folder (appsettings.json lives there). Returns null when
 * the file is missing, so the caller can show an error instead of starting something else.
 */
function resolvePackagedBackend({ resourcesPath, backendUrl, platform = process.platform, exists = fs.existsSync }) {
  if (!resourcesPath) return null;
  const p = platform === 'win32' ? path.win32 : path.posix;
  const cwd = p.join(resourcesPath, 'backend');
  const command = p.join(cwd, packagedBackendFileName(platform));
  if (!exists(command)) return null;
  return { command, args: ['--urls', backendUrl], env: {}, cwd };
}

module.exports = { findDotnet, resolveBackendCommand, resolvePackagedBackend, packagedBackendFileName };
