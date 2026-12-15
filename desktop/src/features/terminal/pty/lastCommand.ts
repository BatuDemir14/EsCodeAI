/** The parts of an xterm buffer this module reads (so it can be tested without a rendered terminal). */
export interface BufferLike {
  baseY: number;
  cursorY: number;
  length: number;
  getLine(index: number): { isWrapped: boolean; translateToString(trimRight?: boolean): string } | undefined;
}

export const MAX_CONTEXT_CHARS = 20_000;

/** Text of buffer rows `from..to` (inclusive); rows that are a soft-wrapped continuation are joined. */
export function readBufferText(buffer: BufferLike, from: number, to: number): string {
  const lines: string[] = [];
  const last = Math.min(to, buffer.length - 1);
  for (let row = Math.max(0, from); row <= last; row++) {
    const line = buffer.getLine(row);
    if (!line) continue;
    const text = line.translateToString(true);
    if (line.isWrapped && lines.length > 0) lines[lines.length - 1] += text;
    else lines.push(text);
  }
  return lines.join('\n');
}

/**
 * The last command and its output: everything from the row where the user last pressed Enter down to the
 * cursor. This is a heuristic (there is no shell integration): it includes the command line itself and the
 * prompt that follows the output. Long output keeps its tail. Without a marker the visible screen is used.
 */
export function lastCommandText(buffer: BufferLike, markerLine: number | undefined, rows: number): string {
  const cursorRow = buffer.baseY + buffer.cursorY;
  const from = markerLine !== undefined && markerLine >= 0 ? markerLine : Math.max(0, cursorRow - rows + 1);
  const text = readBufferText(buffer, from, cursorRow).replace(/\s+$/, '');
  return text.length > MAX_CONTEXT_CHARS ? text.slice(-MAX_CONTEXT_CHARS) : text;
}

/** Wraps terminal text for the chat composer, exactly like the existing "Add to Chat" action. */
export function terminalChatSnippet(text: string): string {
  return `\`\`\`terminal\n${text}\n\`\`\`\nBu terminal çıktısındaki sorunu çözebilir misin?`;
}
