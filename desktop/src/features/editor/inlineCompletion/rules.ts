/** When the editor must not ask for an inline completion at all (no request leaves the app). */

export const MAX_COMPLETION_FILE_CHARS = 1024 * 1024;

export interface TriggerState {
  enabled: boolean;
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

export type SkipReason = 'disabled' | 'selection' | 'readOnly' | 'diff' | 'tooLarge' | 'comment';

/** A line comment starts on this line before the cursor: `//`, `#`, `--`, or a block comment line. */
export function isInsideLineComment(lineBeforeCursor: string): boolean {
  return /^\s*(\/\/|#|--|\/\*|\*|<!--)/.test(lineBeforeCursor) || /(^|\s)\/\/\s/.test(lineBeforeCursor);
}

/** The reason to skip, or null when a request may be sent. */
export function skipReason(state: TriggerState): SkipReason | null {
  if (!state.enabled) return 'disabled';
  if (state.isDiffView) return 'diff';
  if (state.readOnly) return 'readOnly';
  if (state.hasSelection) return 'selection';
  if (state.fileLength > MAX_COMPLETION_FILE_CHARS) return 'tooLarge';
  if (state.lastEditWasSingleChar && isInsideLineComment(state.lineBeforeCursor)) return 'comment';
  return null;
}

const SECRET_NAME =
  /^(\.env.*|id_(rsa|dsa|ecdsa|ed25519).*|\.npmrc|\.netrc|\.pypirc|\.git-credentials|credentials(\.json)?|secrets\.json|.*\.(pem|key|pfx|p12|jks|keystore|ppk|kdbx))$/i;

/** Secret/credential files are never used as context (the backend refuses them as well). */
export function isSecretPath(path: string): boolean {
  const name = path.split(/[\\/:]/).pop() ?? '';
  return SECRET_NAME.test(name);
}
