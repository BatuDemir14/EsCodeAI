/** When the editor must not ask for an inline completion at all (no request leaves the app). */

export const MAX_COMPLETION_FILE_CHARS = 1024 * 1024;

export interface TriggerState {
  enabled: boolean;
  /** Path of the file being edited, as the app names it. */
  filePath: string;
  hasSelection: boolean;
  readOnly: boolean;
  isDiffView: boolean;
  /** Characters in the whole file. */
  fileLength: number;
  /** Text of the cursor line before the cursor. */
  lineBeforeCursor: string;
  /** The last change was one typed character (not a paste, deletion or new line). */
  lastEditWasSingleChar: boolean;
}

export type SkipReason = 'disabled' | 'blockedPath' | 'selection' | 'readOnly' | 'diff' | 'tooLarge' | 'comment';

/** A line comment starts on this line before the cursor: `//`, `#`, `--`, or a block comment line. */
export function isInsideLineComment(lineBeforeCursor: string): boolean {
  return /^\s*(\/\/|#|--|\/\*|\*|<!--)/.test(lineBeforeCursor) || /(^|\s)\/\/\s/.test(lineBeforeCursor);
}

/** The reason to skip, or null when a request may be sent. */
export function skipReason(state: TriggerState): SkipReason | null {
  if (!state.enabled) return 'disabled';
  if (isBlockedPath(state.filePath)) return 'blockedPath';
  if (state.isDiffView) return 'diff';
  if (state.readOnly) return 'readOnly';
  if (state.hasSelection) return 'selection';
  if (state.fileLength > MAX_COMPLETION_FILE_CHARS) return 'tooLarge';
  if (state.lastEditWasSingleChar && isInsideLineComment(state.lineBeforeCursor)) return 'comment';
  return null;
}

// Same lists and algorithm as the backend's InlineCompletionPathPolicy; a shared case table keeps them in step.
const EXCLUDED_DIRECTORIES = ['.git', 'node_modules', 'bin', 'obj', 'dist', '.ssh', '.aws', '.gnupg', '.escode'];
const SECRET_EXTENSIONS = ['.pem', '.key', '.pfx', '.p12', '.jks', '.keystore', '.ppk', '.kdbx', '.crt', '.cer'];
const SECRET_NAMES = [
  '.npmrc',
  '.netrc',
  '.pypirc',
  '.git-credentials',
  'credentials',
  'credentials.json',
  'secrets.json',
  '.htpasswd',
  'known_hosts',
  'authorized_keys'
];
const SECRET_PREFIXES = ['.env', 'id_rsa', 'id_dsa', 'id_ecdsa', 'id_ed25519'];

const clean = (name: string) => name.trim().replace(/[. ]+$/, '');

/** The segment and each of its ':'-separated parts ("root:path", "C:", ".env:stream", "x:.env"). */
function pieces(segment: string): string[] {
  const all = [clean(segment)];
  if (segment.includes(':')) all.push(...segment.split(':').map(clean));
  return all;
}

function isSecretName(name: string): boolean {
  const lower = name.toLowerCase();
  if (lower.length === 0) return false;
  return (
    SECRET_NAMES.includes(lower) ||
    SECRET_PREFIXES.some((p) => lower.startsWith(p)) ||
    SECRET_EXTENSIONS.some((e) => lower.endsWith(e))
  );
}

/**
 * Secret/credential files and files below build or tool folders never leave the app, as the file being
 * completed or as context. Fail closed: every segment and every ':'-part is checked; unreadable paths are blocked.
 */
export function isBlockedPath(path: string): boolean {
  // eslint-disable-next-line no-control-regex
  if (path.trim().length === 0 || /[\u0000-\u001f\u007f-\u009f]/.test(path)) return true;
  const segments = path.split(/[\\/]/).filter((s) => s.length > 0);
  if (segments.length === 0) return true;
  for (let i = 0; i < segments.length; i++) {
    const isFileName = i === segments.length - 1;
    for (const piece of pieces(segments[i])) {
      if (isSecretName(piece)) return true;
      if (!isFileName && EXCLUDED_DIRECTORIES.includes(piece.toLowerCase())) return true;
    }
  }
  return pieces(segments[segments.length - 1]).every((p) => p.length === 0);
}
