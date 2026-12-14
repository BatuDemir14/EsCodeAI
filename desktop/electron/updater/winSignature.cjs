// Windows update gate: electron-updater verifies a downloaded installer's Authenticode signature against the
// `publisherName` that electron-builder writes into resources/app-update.yml, and skips that check when the name is
// missing. So the app updates itself only when that name is present AND the running executable is validly signed.
const fs = require('fs');
const path = require('path');
const { execFile } = require('child_process');

/** The publisher names listed in app-update.yml (`publisherName:` as a scalar or a `- item` list). */
function publisherNamesFromUpdateConfig(yamlText) {
  const lines = String(yamlText || '').split(/\r?\n/);
  const index = lines.findIndex((l) => /^publisherName:/.test(l));
  if (index < 0) return [];
  const inline = lines[index].replace(/^publisherName:\s*/, '').trim();
  if (inline) return [unquote(inline)].filter(Boolean);
  const names = [];
  for (const line of lines.slice(index + 1)) {
    const item = /^\s+-\s+(.+)$/.exec(line);
    if (!item) break;
    names.push(unquote(item[1].trim()));
  }
  return names.filter(Boolean);
}

function unquote(value) {
  return value.replace(/^(['"])(.*)\1$/, '$2').trim();
}

function readPublisherNames(resourcesPath, { readFile = fs.readFileSync } = {}) {
  try {
    return publisherNamesFromUpdateConfig(readFile(path.join(resourcesPath, 'app-update.yml'), 'utf8'));
  } catch {
    return [];
  }
}

/** True when PowerShell reports the executable's Authenticode signature as Valid. The path goes via the environment. */
function isAuthenticodeValid(executablePath, { run = execFile } = {}) {
  return new Promise((resolve) => {
    run(
      'powershell.exe',
      [
        '-NoProfile',
        '-NonInteractive',
        '-Command',
        '(Get-AuthenticodeSignature -LiteralPath $env:ESCODE_SIGNED_FILE).Status.ToString()'
      ],
      { timeout: 10000, windowsHide: true, env: { ...process.env, ESCODE_SIGNED_FILE: executablePath } },
      (err, stdout) => resolve(!err && String(stdout).trim() === 'Valid')
    );
  });
}

module.exports = { publisherNamesFromUpdateConfig, readPublisherNames, isAuthenticodeValid };
