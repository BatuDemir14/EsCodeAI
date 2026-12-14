import { createRequire } from 'node:module';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { PACKAGED_CSP, packagedCspPlugin } from '../csp.mjs';
import { assertVersion, builderFolderFor, publishArgs, ridFor } from '../scripts/publish-backend.mjs';

const require = createRequire(import.meta.url);
const { createConfig } = require('../electron-builder.config.cjs');
const { checkPackagedApp } = require('../scripts/afterPack.cjs');
const { UPDATE_SOURCE } = require('./updater/updatePolicy.cjs');

describe('electron-builder configuration', () => {
  const config = createConfig({});

  it('bundles the published backend for the target platform as an extra resource', () => {
    expect(config.extraResources).toEqual([{ from: 'build/backend/${os}-${arch}', to: 'backend', filter: ['**/*'] }]);
    expect(config.afterPack).toBe('scripts/afterPack.cjs');
  });

  it('unpacks node-pty’s native addon and spawn-helper from the asar archive', () => {
    expect(config.asarUnpack).toEqual(
      expect.arrayContaining(['**/node_modules/node-pty/**/*.node', '**/node_modules/node-pty/**/spawn-helper'])
    );
    expect(config.npmRebuild).toBe(false);
  });

  it('keeps tests and the PTY smoke script out of the package', () => {
    expect(config.files).toEqual(expect.arrayContaining(['!electron/**/*.test.*', '!electron/ptySmoke.cjs']));
  });

  it('turns off the Node.js escape hatches with Electron fuses', () => {
    expect(config.electronFuses).toMatchObject({
      runAsNode: false,
      enableNodeOptionsEnvironmentVariable: false,
      enableNodeCliInspectArguments: false,
      enableEmbeddedAsarIntegrityValidation: true,
      onlyLoadAppFromAsar: true
    });
  });

  it('publishes update metadata for the same repository the app reads updates from', () => {
    expect(config.publish).toEqual([{ ...UPDATE_SOURCE, releaseType: 'draft' }]);
  });

  it('builds the platforms of the issue', () => {
    expect(config.mac.target.map((t) => t.target)).toEqual(['dmg', 'zip']);
    expect(config.mac.target[0].arch).toEqual(['arm64', 'x64']);
    expect(config.win.target).toEqual([{ target: 'nsis', arch: ['x64'] }]);
    expect(config.linux.target.map((t) => t.target)).toEqual(['AppImage', 'deb']);
  });

  it('builds unsigned (ad-hoc on macOS) without signing secrets', () => {
    expect(config.mac.identity).toBe('-');
    expect(config.mac.hardenedRuntime).toBe(false);
    expect(config.mac.notarize).toBe(false);
    expect(config.win.signtoolOptions).toBeUndefined();
  });

  it('signs with the hardened runtime and notarizes only when the CI secrets are present', () => {
    const signedOnly = createConfig({ CSC_LINK: 'x' });
    expect(signedOnly.mac.identity).toBeUndefined();
    expect(signedOnly.mac.hardenedRuntime).toBe(true);
    expect(signedOnly.mac.notarize).toBe(false);

    const notarized = createConfig({ CSC_LINK: 'x', APPLE_API_KEY: 'k', APPLE_API_KEY_ID: 'i', APPLE_API_ISSUER: 's' });
    expect(notarized.mac.notarize).toBe(true);

    const windows = createConfig({ WIN_CSC_LINK: 'x', WIN_PUBLISHER_NAME: 'Example Ltd' });
    expect(windows.win.signtoolOptions).toEqual({ publisherName: ['Example Ltd'] });
    // A publisher name without a certificate would make an unsigned build look updatable.
    expect(createConfig({ WIN_PUBLISHER_NAME: 'Example Ltd' }).win.signtoolOptions).toBeUndefined();
  });

  it('contains no secret values', () => {
    const text = fs.readFileSync(require.resolve('../electron-builder.config.cjs'), 'utf8');
    expect(text).not.toMatch(/-----BEGIN|password\s*[:=]\s*['"][^'"]+['"]/i);
  });
});

describe('packaged Content-Security-Policy', () => {
  it('is strict: no inline or eval script, loopback-only connections, no frames or plugins', () => {
    const directives = Object.fromEntries(
      PACKAGED_CSP.split('; ').map((d) => {
        const [name, ...values] = d.split(' ');
        return [name, values];
      })
    );
    expect(directives['default-src']).toEqual(["'none'"]);
    expect(directives['script-src']).toEqual(["'self'"]);
    expect(directives['connect-src']).toEqual(['http://127.0.0.1:*', 'http://localhost:*', 'http://[::1]:*']);
    expect(directives['object-src']).toEqual(["'none'"]);
    expect(directives['frame-src']).toEqual(["'none'"]);
    expect(directives['base-uri']).toEqual(["'none'"]);
    expect(PACKAGED_CSP).not.toMatch(/unsafe-eval|https?:\/\/(?!127\.0\.0\.1|localhost|\[::1\])|wss?:/);
    expect(PACKAGED_CSP).not.toMatch(/(^|\s)\*(\s|;|$)/);
  });

  it('is added to index.html by production builds only', () => {
    const plugin = packagedCspPlugin();
    expect(plugin.apply).toBe('build');
    const html = plugin.transformIndexHtml('<html><head><title>x</title></head></html>');
    expect(html).toContain(`<meta http-equiv="Content-Security-Policy" content="${PACKAGED_CSP}" />`);
    expect(html.indexOf('Content-Security-Policy')).toBeLessThan(html.indexOf('<title>'));
  });
});

describe('backend publishing', () => {
  it('maps platforms to .NET runtime identifiers and electron-builder folders', () => {
    expect(ridFor('darwin', 'arm64')).toBe('osx-arm64');
    expect(ridFor('darwin', 'x64')).toBe('osx-x64');
    expect(ridFor('win32', 'x64')).toBe('win-x64');
    expect(ridFor('linux', 'x64')).toBe('linux-x64');
    expect(() => ridFor('linux', 'ia32')).toThrow(/Unsupported/);
    expect(builderFolderFor('osx-arm64')).toBe('mac-arm64');
    expect(builderFolderFor('win-x64')).toBe('win-x64');
    expect(builderFolderFor('linux-x64')).toBe('linux-x64');
  });

  it('publishes self-contained, single-file, with the package.json version', () => {
    const args = publishArgs({ rid: 'osx-arm64', version: '1.4.2', outDir: '/o', project: '/p.csproj' });
    expect(args).toEqual(
      expect.arrayContaining(['-r', 'osx-arm64', '--self-contained', 'true', '-p:PublishSingleFile=true'])
    );
    expect(args).toContain('-p:Version=1.4.2');
    expect(args).toContain('-p:InformationalVersion=1.4.2');
  });

  it('rejects a version that is not a plain release number', () => {
    expect(assertVersion('1.0.0')).toBe('1.0.0');
    expect(assertVersion('1.0.0-beta.1')).toBe('1.0.0-beta.1');
    for (const bad of ['1.0', 'v1.0.0', '1.0.0;rm -rf /', '1.0.0 -p:X=1', undefined]) {
      expect(() => assertVersion(bad)).toThrow(/invalid version/);
    }
  });
});

describe('afterPack check', () => {
  function fakeContext(platform, { backend = true, csp = true } = {}) {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'escode-afterpack-'));
    fs.mkdirSync(path.join(root, 'project', 'dist'), { recursive: true });
    fs.writeFileSync(
      path.join(root, 'project', 'dist', 'index.html'),
      csp ? '<head><meta http-equiv="Content-Security-Policy" content="x" /></head>' : '<head></head>'
    );
    const resources =
      platform === 'darwin'
        ? path.join(root, 'out', 'EsCode AI IDE.app', 'Contents', 'Resources')
        : path.join(root, 'out', 'resources');
    const exe = platform === 'win32' ? 'EsCode.Api.exe' : 'EsCode.Api';
    fs.mkdirSync(path.join(resources, 'backend'), { recursive: true });
    if (backend) fs.writeFileSync(path.join(resources, 'backend', exe), 'x', { mode: 0o644 });
    const helperDir = path.join(
      resources,
      'app.asar.unpacked',
      'node_modules',
      'node-pty',
      'prebuilds',
      'darwin-arm64'
    );
    fs.mkdirSync(helperDir, { recursive: true });
    fs.writeFileSync(path.join(helperDir, 'spawn-helper'), 'x', { mode: 0o644 });
    return {
      root,
      helper: path.join(helperDir, 'spawn-helper'),
      context: {
        appOutDir: path.join(root, 'out'),
        electronPlatformName: platform,
        packager: { appInfo: { productFilename: 'EsCode AI IDE' }, projectDir: path.join(root, 'project') }
      }
    };
  }

  it.runIf(process.platform !== 'win32')('makes the backend and spawn-helper executable', () => {
    const { root, context, helper } = fakeContext('darwin');
    try {
      const { backend } = checkPackagedApp(context);
      expect(fs.statSync(backend).mode & 0o111).toBe(0o111);
      expect(fs.statSync(helper).mode & 0o111).toBe(0o111);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  });

  it('fails the build when the backend was not published', () => {
    const { root, context } = fakeContext('linux', { backend: false });
    try {
      expect(() => checkPackagedApp(context)).toThrow(/Bundled backend missing/);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  });

  it('fails the build when the UI has no Content-Security-Policy', () => {
    const { root, context } = fakeContext('win32', { csp: false });
    try {
      expect(() => checkPackagedApp(context)).toThrow(/Content-Security-Policy/);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  });
});
