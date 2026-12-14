// Static checks of the start scripts in the repository root (issue #58). Start-EsCode.bat runs Start-EsCode.ps1 with
// Windows PowerShell 5.1, which reads a file without a byte order mark in the ANSI code page and knows no
// PowerShell 7 syntax; the smoke mode of both scripts runs in CI, these checks catch the rest early on any machine.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { terminalCommand, TURKISH } from '../scripts/smoke-api.mjs';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const read = (name) => fs.readFileSync(path.join(repoRoot, name), 'utf8');

// Lines that are not comments: the rules below are about code.
const codeLines = (text) => text.split(/\r?\n/).filter((line) => !line.trim().startsWith('#'));

describe('Start-EsCode.ps1 (Windows PowerShell 5.1)', () => {
  const script = read('Start-EsCode.ps1');

  it('is plain ASCII, so the ANSI code page cannot change what PowerShell 5.1 reads', () => {
    const offending = [...script].filter((ch) => ch.charCodeAt(0) > 0x7e && ch !== '\u00a0');
    expect(offending).toEqual([]);
    expect(script.charCodeAt(0)).not.toBe(0xfeff);
  });

  it('uses no PowerShell 7-only syntax', () => {
    const code = codeLines(script).join('\n');
    expect(code).not.toMatch(/\?\?/); // null-coalescing
    expect(code).not.toMatch(/\s\?\s[^:]+\s:\s/); // ternary
    expect(code).not.toMatch(/::new\(/);
    expect(code).not.toMatch(/&&|\|\|/); // pipeline chain operators
  });

  it('calls web cmdlets with -UseBasicParsing (no Internet Explorer engine on a fresh Windows)', () => {
    const calls = codeLines(script).filter((line) => /Invoke-(RestMethod|WebRequest)/.test(line));
    expect(calls.length).toBeGreaterThan(0);
    for (const line of calls) expect(line).toContain('-UseBasicParsing');
  });

  it('has a smoke mode that never waits for a key press', () => {
    expect(script).toMatch(/\[switch\]\$SmokeTest/);
    expect(script).toMatch(/if \(-not \$SmokeTest\) \{ Read-Host/);
    expect(script.match(/Read-Host/g)).toHaveLength(1);
  });

  it('stops the backend it started when the window is closed, and lets the backend watch the launcher', () => {
    expect(script).toMatch(/ESCODE_PARENT_PID = "\$PID"/);
    expect(script).toMatch(/finally \{[\s\S]*Stop-BackendTree \$backend/);
  });
});

describe('Start-EsCode.bat', () => {
  const bat = read('Start-EsCode.bat');

  it('passes its arguments on and returns the exit code of the PowerShell script', () => {
    expect(bat).toMatch(/-File "%~dp0Start-EsCode\.ps1" %\*/);
    expect(bat).toMatch(/exit \/b %ERRORLEVEL%/i);
  });

  it('is ASCII (cmd.exe reads it in the OEM code page)', () => {
    expect([...bat].every((ch) => ch.charCodeAt(0) < 0x80)).toBe(true);
  });
});

describe('launcher API smoke test', () => {
  it('prints Turkish text through the platform shell', () => {
    expect(terminalCommand('win32')).toContain(`Write-Output '${TURKISH}'`);
    expect(terminalCommand('linux')).toContain(`echo '${TURKISH}'`);
    expect(TURKISH).toMatch(/İ/);
  });
});
