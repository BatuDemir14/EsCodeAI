/** One piece of a value prepared for display: literal text, or a visible escape of a character that would hide. */
export interface DisplayPart {
  text: string;
  escaped: boolean;
}

export interface SafeDisplay {
  parts: DisplayPart[];
  /** True when something in the value could mislead a reader (hidden characters, quotes, spaces in a program name). */
  suspicious: boolean;
  /** Characters cut off at the end; 0 when the whole value is shown. */
  truncated: number;
}

/** Default number of characters shown per value before it is cut visibly. */
export const MAX_DISPLAY_CHARS = 400;

/**
 * Control, format (bidi overrides and isolates, zero-width, BOM, U+061C …), separator, private-use and unassigned
 * characters, and any white space other than a plain space: all of them are shown as `\u{XXXX}`.
 */
const HIDDEN = /[\p{Cc}\p{Cf}\p{Co}\p{Cn}\p{Zl}\p{Zp}]|[^\S ]/u;

/**
 * Renders a value of a hook definition unambiguously: wrapped in double quotes like a JSON string, with `"` and
 * `\` escaped, every hidden character replaced by a highlighted `\u{XXXX}` escape, and a visible cut after
 * `maxChars`. `isProgram` also flags white space in a program name.
 */
export function toSafeDisplay(value: string, options: { maxChars?: number; isProgram?: boolean } = {}): SafeDisplay {
  const maxChars = options.maxChars ?? MAX_DISPLAY_CHARS;
  const chars = Array.from(value);
  const shown = chars.slice(0, maxChars);
  const parts: DisplayPart[] = [{ text: '"', escaped: false }];
  let suspicious = false;
  const push = (text: string, escaped: boolean) => {
    const last = parts[parts.length - 1];
    if (last && last.escaped === escaped && !escaped) last.text += text;
    else parts.push({ text, escaped });
  };

  for (const c of chars) {
    if (HIDDEN.test(c) || c === '"') suspicious = true;
  }
  for (const c of shown) {
    if (HIDDEN.test(c)) {
      push(`\\u{${c.codePointAt(0)!.toString(16).toUpperCase().padStart(4, '0')}}`, true);
    } else if (c === '"' || c === '\\') {
      push(`\\${c}`, false);
    } else {
      push(c, false);
    }
  }
  push('"', false);
  if (options.isProgram && /\s/.test(value)) suspicious = true;
  return { parts, suspicious, truncated: chars.length - shown.length };
}

/**
 * Splits a command given without `args` the way the backend does (HookCommandLine): white space separates words,
 * double or single quotes group a word and are removed, nothing else is special. Null on an unclosed quote.
 */
export function splitCommand(commandLine: string): string[] | null {
  const words: string[] = [];
  let current = '';
  let inWord = false;
  let quote = '';
  for (const c of commandLine) {
    if (quote) {
      if (c === quote) quote = '';
      else current += c;
      continue;
    }
    if (c === '"' || c === "'") {
      quote = c;
      inWord = true;
    } else if (/\s/.test(c)) {
      if (inWord) words.push(current);
      current = '';
      inWord = false;
    } else {
      current += c;
      inWord = true;
    }
  }
  if (quote) return null;
  if (inWord) words.push(current);
  return words;
}

/** Program and arguments as the backend will start them; a shell hook is one command line. */
export function hookArgv(hook: { command: string; args?: string[] | null; shell: boolean }): string[] {
  if (hook.shell) return [hook.command];
  if (hook.args) return [hook.command, ...hook.args];
  return splitCommand(hook.command) ?? [hook.command];
}
