// Is the running macOS app signed with a Developer ID? Squirrel.Mac (used by electron-updater) only installs an
// update signed by the same identity, so an unsigned or ad-hoc signed build does not check for updates at all.
const { execFile } = require('child_process');
const path = require('path');

/** The .app bundle that contains the executable, or null outside a bundle. */
function appBundleOf(executablePath) {
  const marker = '.app/Contents/MacOS/';
  const index = executablePath.indexOf(marker);
  return index < 0 ? null : executablePath.slice(0, index + 4);
}

/** Parses `codesign -dv --verbose=2` output (it writes to stderr). */
function isDeveloperIdSignature(codesignOutput) {
  const text = String(codesignOutput || '');
  return (
    /^Authority=Developer ID Application: /m.test(text) &&
    /^TeamIdentifier=[A-Z0-9]{10}$/m.test(text) &&
    !/^Signature=adhoc$/m.test(text)
  );
}

function isDeveloperIdSigned(executablePath, { run = execFile } = {}) {
  // POSIX path rules: this only ever runs on macOS (and its tests run everywhere).
  const bundle = appBundleOf(path.posix.resolve(executablePath));
  if (!bundle) return Promise.resolve(false);
  return new Promise((resolve) => {
    run('/usr/bin/codesign', ['-dv', '--verbose=2', bundle], { timeout: 5000 }, (err, stdout, stderr) => {
      resolve(!err && isDeveloperIdSignature(`${stdout || ''}\n${stderr || ''}`));
    });
  });
}

module.exports = { appBundleOf, isDeveloperIdSignature, isDeveloperIdSigned };
