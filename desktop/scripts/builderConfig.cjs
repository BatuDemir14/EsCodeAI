// electron-builder configuration (issue #19), used by electron-builder.config.cjs. Builds:
//   macOS   dmg + zip (zip is what electron-updater installs), arm64 and x64 as separate builds
//   Windows NSIS installer, x64
//   Linux   AppImage (self-updating) + deb, x64
// The self-contained backend from scripts/publish-backend.mjs is copied to resources/backend. Signing happens only
// when the CI secrets are present (see docs/PAKETLEME_VE_GUNCELLEME.md); without them the build is unsigned.

/** Both signing identities come from the environment (CI secrets); nothing secret is in this file. */
function hasMacSigningIdentity(env = process.env) {
  return Boolean(env.CSC_LINK || env.CSC_NAME);
}

function hasNotarizationCredentials(env = process.env) {
  return Boolean(env.APPLE_API_KEY && env.APPLE_API_KEY_ID && env.APPLE_API_ISSUER);
}

function hasWindowsSigning(env = process.env) {
  return Boolean((env.WIN_CSC_LINK || env.CSC_LINK) && env.WIN_PUBLISHER_NAME);
}

function createConfig(env = process.env) {
  const macSigned = hasMacSigningIdentity(env);
  return {
    appId: 'com.escode.ai-ide',
    productName: 'EsCode AI IDE',
    copyright: 'Copyright © EsCode AI',
    directories: { output: 'release', buildResources: 'buildResources' },

    // Only what the main process needs at run time; the renderer is the Vite bundle in dist/. Tests, the PTY smoke
    // script and the native sources of node-pty stay out.
    files: [
      'package.json',
      'dist/**/*',
      'electron/**/*.cjs',
      '!electron/**/*.test.*',
      '!electron/ptySmoke.cjs',
      '!**/node_modules/node-pty/{src,deps,third_party,scripts,typings,binding.gyp}/**',
      '!**/node_modules/node-pty/{src,deps,third_party,scripts,typings,binding.gyp}',
      '!**/node_modules/node-pty/build/{deps,node_gyp_bins}/**',
      '!**/node_modules/node-pty/lib/**/*.test.js',
      // Build-time headers of node-pty's addon.
      '!**/node_modules/node-addon-api/**',
      '!**/*.{map,md,ts,pdb}'
    ],
    // Native code cannot be loaded from inside app.asar: node-pty's addon and its macOS spawn-helper are unpacked.
    asarUnpack: ['**/node_modules/node-pty/**/*.node', '**/node_modules/node-pty/**/spawn-helper'],
    // node-pty 1.1.0 is a Node-API addon (prebuilt for macOS / Windows, built from source on Linux by `npm ci`), so
    // the same binary loads in Electron: no rebuild, and no Electron headers download during the build.
    npmRebuild: false,
    nodeGypRebuild: false,

    extraResources: [{ from: 'build/backend/${os}-${arch}', to: 'backend', filter: ['**/*'] }],
    afterPack: 'scripts/afterPack.cjs',

    // Electron fuses (Electron 34): flipped in the binary at package time.
    electronFuses: {
      runAsNode: false,
      enableNodeOptionsEnvironmentVariable: false,
      enableNodeCliInspectArguments: false,
      enableEmbeddedAsarIntegrityValidation: true,
      onlyLoadAppFromAsar: true,
      // The app keeps no cookies worth protecting (the API uses a per-launch bearer token), and Chromium's cookie
      // encryption reads a key from the macOS Keychain at start-up, which prompts again after every re-signing of
      // an unsigned build. Off.
      enableCookieEncryption: false,
      loadBrowserProcessSpecificV8Snapshot: false,
      // Kept on: the app page and its Monaco workers are served from file://.
      grantFileProtocolExtraPrivileges: true
    },

    // Release source for electron-updater's metadata (latest*.yml). Publishing itself is done by the release
    // workflow (`--publish never` here); the app reads only this repository (electron/updater/updatePolicy.cjs).
    publish: [{ provider: 'github', owner: 'emresoyleriz', repo: 'EsCodeAI', releaseType: 'draft' }],

    mac: {
      category: 'public.app-category.developer-tools',
      // node-pty prebuilds of the other operating system.
      files: ['!**/node_modules/node-pty/prebuilds/win32-*/**'],
      target: [
        { target: 'dmg', arch: ['arm64', 'x64'] },
        { target: 'zip', arch: ['arm64', 'x64'] }
      ],
      // Hardened runtime with a Developer ID. An unsigned local build is ad-hoc signed instead (Apple Silicon runs
      // no unsigned code), and ad-hoc signing cannot use the hardened runtime with Electron's pre-signed frameworks.
      hardenedRuntime: macSigned,
      gatekeeperAssess: false,
      entitlements: 'buildResources/entitlements.mac.plist',
      entitlementsInherit: 'buildResources/entitlements.mac.plist',
      // Developer ID from CSC_LINK / CSC_KEY_PASSWORD; without it the app is only ad-hoc signed ("-").
      identity: macSigned ? undefined : '-',
      notarize: macSigned && hasNotarizationCredentials(env)
    },
    dmg: { writeUpdateInfo: false },

    win: {
      target: [{ target: 'nsis', arch: ['x64'] }],
      files: ['!**/node_modules/node-pty/prebuilds/darwin-*/**', '!**/node_modules/node-pty/prebuilds/win32-arm64/**'],
      // Authenticode with WIN_CSC_LINK / WIN_CSC_KEY_PASSWORD when present. Only a signed build records the
      // publisher name (WIN_PUBLISHER_NAME, the certificate subject's CN) in app-update.yml; electron-updater then
      // verifies every downloaded installer against it, and the app refuses to self-update without it.
      ...(hasWindowsSigning(env) ? { signtoolOptions: { publisherName: [env.WIN_PUBLISHER_NAME] } } : {})
    },
    nsis: {
      oneClick: false,
      perMachine: false,
      allowToChangeInstallationDirectory: true,
      deleteAppDataOnUninstall: false
    },

    linux: {
      target: [
        { target: 'AppImage', arch: ['x64'] },
        { target: 'deb', arch: ['x64'] }
      ],
      category: 'Development',
      files: ['!**/node_modules/node-pty/prebuilds/**'],
      executableName: 'escode-ai-ide',
      maintainer: 'EsCode AI <https://github.com/emresoyleriz/EsCodeAI>',
      synopsis: 'Local AI coding IDE'
    }
  };
}

module.exports = { createConfig, hasMacSigningIdentity, hasWindowsSigning };
