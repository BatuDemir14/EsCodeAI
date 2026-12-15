// Publishes the .NET backend as a self-contained, single-file executable for one runtime, into
// desktop/build/backend/<os>-<arch> where electron-builder picks it up (extraResources, see
// electron-builder.config.cjs). The target machine needs no .NET. The version comes from desktop/package.json, so
// the app and the backend always report the same version.
//
//   node scripts/publish-backend.mjs                 # this machine's platform and architecture
//   node scripts/publish-backend.mjs --rid osx-x64   # another runtime (cross-publishing works for every RID)
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const desktopDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const projectPath = path.resolve(desktopDir, '..', 'backend', 'EsCode.Api', 'EsCode.Api.csproj');

export const SUPPORTED_RIDS = ['osx-arm64', 'osx-x64', 'win-x64', 'linux-x64'];

/** The .NET runtime identifier for a Node.js platform / architecture pair. */
export function ridFor(platform, arch) {
  const os = { darwin: 'osx', win32: 'win', linux: 'linux' }[platform];
  const rid = os && `${os}-${arch}`;
  if (!rid || !SUPPORTED_RIDS.includes(rid)) throw new Error(`Unsupported platform for packaging: ${platform}-${arch}`);
  return rid;
}

/** The folder name electron-builder expands from `${os}-${arch}` (mac / win / linux). */
export function builderFolderFor(rid) {
  if (!SUPPORTED_RIDS.includes(rid)) throw new Error(`Unsupported runtime identifier: ${rid}`);
  const [os, arch] = rid.split('-');
  return `${{ osx: 'mac', win: 'win', linux: 'linux' }[os]}-${arch}`;
}

/** Plain release versions only (x.y.z with an optional pre-release tag); anything else could inject arguments. */
export function assertVersion(version) {
  if (typeof version !== 'string' || !/^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$/.test(version)) {
    throw new Error(`desktop/package.json has an invalid version: ${version}`);
  }
  return version;
}

export function publishArgs({ rid, version, outDir, project = projectPath }) {
  return [
    'publish',
    project,
    '--nologo',
    '-c',
    'Release',
    '-r',
    rid,
    '--self-contained',
    'true',
    '-o',
    outDir,
    '-p:PublishSingleFile=true',
    `-p:Version=${assertVersion(version)}`,
    `-p:InformationalVersion=${version}`,
    '-p:DebugType=none',
    '-p:DebugSymbols=false',
    '-p:GenerateDocumentationFile=false'
  ];
}

function parseRid(argv) {
  const index = argv.indexOf('--rid');
  return index >= 0 ? argv[index + 1] : ridFor(process.platform, process.arch);
}

function main() {
  const rid = parseRid(process.argv.slice(2));
  if (!SUPPORTED_RIDS.includes(rid)) throw new Error(`Unsupported runtime identifier: ${rid}`);
  const { version } = JSON.parse(fs.readFileSync(path.join(desktopDir, 'package.json'), 'utf8'));
  const outDir = path.join(desktopDir, 'build', 'backend', builderFolderFor(rid));

  fs.rmSync(outDir, { recursive: true, force: true });
  const dotnet =
    process.env.DOTNET_HOST_PATH && fs.existsSync(process.env.DOTNET_HOST_PATH)
      ? process.env.DOTNET_HOST_PATH
      : 'dotnet';
  console.log(`Publishing EsCode.Api ${version} for ${rid} -> ${path.relative(desktopDir, outDir)}`);
  const result = spawnSync(dotnet, publishArgs({ rid, version, outDir }), { stdio: 'inherit', shell: false });
  if (result.status !== 0) throw new Error(`dotnet publish failed (${result.status ?? result.error})`);

  const exe = path.join(outDir, rid.startsWith('win') ? 'EsCode.Api.exe' : 'EsCode.Api');
  if (!fs.existsSync(exe)) throw new Error(`dotnet publish did not produce ${exe}`);
  // Debug symbols and the development settings file have no place in a package.
  for (const name of fs.readdirSync(outDir)) {
    if (name.endsWith('.pdb') || name === 'appsettings.Development.json') fs.rmSync(path.join(outDir, name));
  }
  if (!rid.startsWith('win')) fs.chmodSync(exe, 0o755);
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    main();
  } catch (err) {
    console.error(`[publish-backend] ${err.message}`);
    process.exit(1);
  }
}
