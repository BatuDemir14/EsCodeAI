export type Platform = 'mac' | 'windows' | 'linux';

/** The parts of `navigator` that identify the operating system. */
export interface PlatformSource {
  userAgentData?: { platform?: string };
  platform?: string;
  userAgent?: string;
}

/** Maps a platform hint (`MacIntel`, `Win32`, `macOS`, a user-agent string, ...) to a known platform. */
export function parsePlatform(hint: string): Platform | null {
  const value = hint.toLowerCase();
  // "darwin" contains "win", so macOS has to be recognised before Windows.
  if (/mac|darwin|iphone|ipad/.test(value)) return 'mac';
  if (/win/.test(value)) return 'windows';
  if (/linux|x11|bsd|cros/.test(value)) return 'linux';
  return null;
}

/** Detects the operating system the UI runs on; an unrecognised environment counts as Linux. */
export function detectPlatform(source: PlatformSource = navigator as PlatformSource): Platform {
  for (const hint of [source.userAgentData?.platform, source.platform, source.userAgent]) {
    const platform = hint ? parsePlatform(hint) : null;
    if (platform) return platform;
  }
  return 'linux';
}

export interface TerminalLabels {
  /** Name of the shell commands run in. */
  title: string;
  /** First line of an empty terminal. */
  banner: string;
  /** Lower-case prefix of terminal instance names ("terminal 1"). */
  instanceName: string;
  /** Prompt marker in front of the command line. */
  prompt: string;
  /** Placeholder of the command input. */
  inputHint: string;
  /** Formats the echoed prompt line that precedes a command's output. */
  promptLine: (workingDirectory: string, command: string) => string;
}

/** Terminal wording for the shell the backend uses: PowerShell on Windows, the system shell elsewhere. */
export function terminalLabels(platform: Platform = detectPlatform()): TerminalLabels {
  if (platform === 'windows') {
    return {
      title: 'PowerShell',
      banner: 'EsCode Integrated PowerShell Terminal',
      instanceName: 'powershell',
      prompt: 'PS>',
      inputHint: 'Enter PowerShell / dotnet / git / npm command (↑↓ geçmiş, cls temizle)...',
      promptLine: (cwd, command) => `PS ${cwd}> ${command}\n`
    };
  }
  return {
    title: 'Terminal',
    banner: 'EsCode Integrated Terminal',
    instanceName: 'terminal',
    prompt: '$',
    inputHint: 'Enter shell / dotnet / git / npm command (↑↓ geçmiş, clear temizle)...',
    promptLine: (cwd, command) => `${cwd} $ ${command}\n`
  };
}

/** Rewrites a shortcut hint for the platform: `Ctrl+S` stays on Windows/Linux and becomes `Cmd+S` on macOS. */
export function shortcutLabel(shortcut: string, platform: Platform = detectPlatform()): string {
  return platform === 'mac' ? shortcut.replace(/\bCtrl\b/g, 'Cmd') : shortcut;
}
