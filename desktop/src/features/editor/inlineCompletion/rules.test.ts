import { describe, expect, it } from 'vitest';
import { cursorWindow, openTabSnippets } from './context';
import { isInsideLineComment, isSecretPath, MAX_COMPLETION_FILE_CHARS, skipReason, type TriggerState } from './rules';

const ok: TriggerState = {
  enabled: true,
  hasSelection: false,
  readOnly: false,
  isDiffView: false,
  fileLength: 1000,
  lineBeforeCursor: '  const x = ',
  lastEditWasSingleChar: true
};

describe('skipReason (no request is sent)', () => {
  it('allows ordinary typing', () => {
    expect(skipReason(ok)).toBeNull();
  });

  it.each<[Partial<TriggerState>, string]>([
    [{ enabled: false }, 'disabled'],
    [{ hasSelection: true }, 'selection'],
    [{ readOnly: true }, 'readOnly'],
    [{ isDiffView: true }, 'diff'],
    [{ fileLength: MAX_COMPLETION_FILE_CHARS + 1 }, 'tooLarge'],
    [{ lineBeforeCursor: '  // compute the to', lastEditWasSingleChar: true }, 'comment'],
    [{ lineBeforeCursor: '# load the confi', lastEditWasSingleChar: true }, 'comment'],
    [{ lineBeforeCursor: 'const a = 1; // ad', lastEditWasSingleChar: true }, 'comment']
  ])('skips %o as %s', (change, reason) => {
    expect(skipReason({ ...ok, ...change })).toBe(reason);
  });

  it('still completes a comment line after a paste or a new line, and a file of exactly 1 MB', () => {
    expect(skipReason({ ...ok, lineBeforeCursor: '  // TODO', lastEditWasSingleChar: false })).toBeNull();
    expect(skipReason({ ...ok, fileLength: MAX_COMPLETION_FILE_CHARS })).toBeNull();
  });

  it('recognises line comments but not URLs or division', () => {
    expect(isInsideLineComment('  // x')).toBe(true);
    expect(isInsideLineComment(' * docs')).toBe(true);
    expect(isInsideLineComment("const url = 'http://a.b/c'")).toBe(false);
    expect(isInsideLineComment('const half = a / 2')).toBe(false);
  });
});

describe('context', () => {
  it('sends the last 150 lines before and 50 after the cursor', () => {
    expect(cursorWindow(400, 1000)).toEqual({ startLine: 251, endLine: 450 });
    expect(cursorWindow(10, 20)).toEqual({ startLine: 1, endLine: 20 });
  });

  it('takes short excerpts of at most two other tabs and never secret files', () => {
    const snippets = openTabSnippets(
      [
        { relativePath: 'src/add.ts', content: 'self' },
        { relativePath: '.env', content: 'API_KEY=1' },
        { relativePath: 'api:certs/a.pem', content: 'key' },
        { relativePath: 'src/types.ts', content: Array.from({ length: 100 }, (_, i) => `line ${i}`).join('\n') },
        { relativePath: 'src/util.ts', content: 'export const one = 1;' },
        { relativePath: 'src/more.ts', content: 'x' }
      ],
      'src/add.ts'
    );

    expect(snippets.map((s) => s.filePath)).toEqual(['src/types.ts', 'src/util.ts']);
    expect(snippets[0].content.split('\n')).toHaveLength(30);
  });

  it('knows secret file names, also with a root prefix', () => {
    expect(isSecretPath('.env.local')).toBe(true);
    expect(isSecretPath('api:config/id_rsa')).toBe(true);
    expect(isSecretPath('src/env.ts')).toBe(false);
  });
});
