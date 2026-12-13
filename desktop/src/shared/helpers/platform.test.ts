import { describe, expect, it } from 'vitest';
import { detectPlatform, parsePlatform, shortcutLabel, terminalLabels } from './platform';

const MAC_UA = 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 Chrome/132.0.0.0 Electron/34.2.0';
const WINDOWS_UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/132.0.0.0 Electron/34.2.0';
const LINUX_UA = 'Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 Chrome/132.0.0.0 Electron/34.2.0';

describe('detectPlatform', () => {
  it('recognises macOS from each navigator hint', () => {
    expect(detectPlatform({ userAgentData: { platform: 'macOS' } })).toBe('mac');
    expect(detectPlatform({ platform: 'MacIntel' })).toBe('mac');
    expect(detectPlatform({ userAgent: MAC_UA })).toBe('mac');
  });

  it('recognises Windows from each navigator hint', () => {
    expect(detectPlatform({ userAgentData: { platform: 'Windows' } })).toBe('windows');
    expect(detectPlatform({ platform: 'Win32' })).toBe('windows');
    expect(detectPlatform({ userAgent: WINDOWS_UA })).toBe('windows');
  });

  it('recognises Linux and falls back to it for an unknown environment', () => {
    expect(detectPlatform({ platform: 'Linux x86_64' })).toBe('linux');
    expect(detectPlatform({ userAgent: LINUX_UA })).toBe('linux');
    expect(detectPlatform({})).toBe('linux');
  });

  it('does not mistake "darwin" for Windows', () => {
    expect(parsePlatform('darwin')).toBe('mac');
    expect(parsePlatform('win32')).toBe('windows');
    expect(parsePlatform('')).toBeNull();
  });

  it('prefers the most specific hint and skips empty ones', () => {
    expect(detectPlatform({ userAgentData: { platform: '' }, platform: '', userAgent: WINDOWS_UA })).toBe('windows');
    expect(detectPlatform({ userAgentData: { platform: 'macOS' }, userAgent: WINDOWS_UA })).toBe('mac');
  });
});

describe('terminalLabels', () => {
  it('never mentions PowerShell on macOS', () => {
    const labels = terminalLabels('mac');
    const text = [
      labels.title,
      labels.banner,
      labels.instanceName,
      labels.prompt,
      labels.inputHint,
      labels.promptLine('/ws', 'ls')
    ];

    expect(labels.title).toBe('Terminal');
    expect(labels.instanceName).toBe('terminal');
    expect(labels.promptLine('/ws', 'ls')).toBe('/ws $ ls\n');
    expect(text.join(' ')).not.toMatch(/powershell|PS>/i);
  });

  it('labels the terminal as PowerShell on Windows', () => {
    const labels = terminalLabels('windows');

    expect(labels.title).toBe('PowerShell');
    expect(labels.banner).toBe('EsCode Integrated PowerShell Terminal');
    expect(labels.instanceName).toBe('powershell');
    expect(labels.prompt).toBe('PS>');
    expect(labels.inputHint).toContain('PowerShell');
    expect(labels.promptLine('C:\\ws', 'dir')).toBe('PS C:\\ws> dir\n');
  });

  it('uses the generic terminal wording on Linux', () => {
    expect(terminalLabels('linux').title).toBe('Terminal');
  });
});

describe('shortcutLabel', () => {
  it('shows Cmd on macOS', () => {
    expect(shortcutLabel('Ctrl+P', 'mac')).toBe('Cmd+P');
    expect(shortcutLabel('Inline Edit (Ctrl+K)', 'mac')).toBe('Inline Edit (Cmd+K)');
    expect(shortcutLabel('Shift+F12', 'mac')).toBe('Shift+F12');
  });

  it('keeps Ctrl on Windows and Linux', () => {
    expect(shortcutLabel('Ctrl+P', 'windows')).toBe('Ctrl+P');
    expect(shortcutLabel('Ctrl+S', 'linux')).toBe('Ctrl+S');
  });
});
