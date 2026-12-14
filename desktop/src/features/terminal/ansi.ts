const ANSI_ESCAPE_PATTERN = new RegExp(`${String.fromCharCode(27)}\\[[0-9;]*[a-zA-Z]`, 'g');

/** Removes ANSI colour / cursor escape sequences from terminal output. */
export function stripAnsi(chunk: string): string {
  return chunk.replace(ANSI_ESCAPE_PATTERN, '');
}
