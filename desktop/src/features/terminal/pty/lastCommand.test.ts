import { Terminal } from '@xterm/xterm';
import { describe, expect, it } from 'vitest';
import { MAX_CONTEXT_CHARS, lastCommandText, readBufferText, terminalChatSnippet } from './lastCommand';

/** A real xterm.js terminal without a DOM (it only parses into its buffer). */
async function terminalWith(text: string, size = { cols: 20, rows: 6 }) {
  const term = new Terminal({ ...size, scrollback: 2000 });
  await new Promise<void>((resolve) => term.write(text, resolve));
  return term;
}
const write = (term: Terminal, text: string) => new Promise<void>((resolve) => term.write(text, resolve));

describe('readBufferText', () => {
  it('joins soft-wrapped rows and drops colour codes', async () => {
    const term = await terminalWith('\x1b[31mred\x1b[0m\r\nabcdefghijklmnopqrstuvwxyz\r\nend');
    expect(readBufferText(term.buffer.active, 0, 5)).toBe('red\nabcdefghijklmnopqrstuvwxyz\nend\n\n');
  });
});

describe('lastCommandText', () => {
  it('returns the command line and everything printed after it', async () => {
    const term = await terminalWith('$ echo old\r\nold\r\n$ ');
    const marker = term.registerMarker(0); // the user presses Enter on this row
    await write(term, 'npm test\r\nFAIL a.test.ts\r\n1 failed\r\n$ ');

    expect(lastCommandText(term.buffer.active, marker.line, term.rows)).toBe('$ npm test\nFAIL a.test.ts\n1 failed\n$');
  });

  it('follows the marker when the output scrolls into the scrollback', async () => {
    const term = await terminalWith('$ ');
    const marker = term.registerMarker(0);
    const lines = Array.from({ length: 30 }, (_, i) => `line ${i}`);
    await write(term, `seq\r\n${lines.join('\r\n')}\r\n$ `);

    const text = lastCommandText(term.buffer.active, marker.line, term.rows);
    expect(text.startsWith('$ seq\nline 0\n')).toBe(true);
    expect(text.endsWith('line 29\n$')).toBe(true);
  });

  it('falls back to the visible screen when no command was entered yet', async () => {
    const term = await terminalWith('welcome\r\n$ ');
    expect(lastCommandText(term.buffer.active, undefined, term.rows)).toBe('welcome\n$');
  });

  it('keeps the tail of very long output', async () => {
    const term = await terminalWith('$ ', { cols: 100, rows: 10 });
    const marker = term.registerMarker(0);
    const term2 = term;
    await write(
      term2,
      `big\r\n${Array.from({ length: 400 }, (_, i) => `${'x'.repeat(90)} ${i}`).join('\r\n')}\r\nLAST`
    );

    const text = lastCommandText(term2.buffer.active, marker.line, term2.rows);
    expect(text).toHaveLength(MAX_CONTEXT_CHARS);
    expect(text.endsWith('LAST')).toBe(true);
  });
});

describe('terminalChatSnippet', () => {
  it('wraps the text in a terminal code block', () => {
    expect(terminalChatSnippet('boom')).toBe(
      '```terminal\nboom\n```\nBu terminal çıktısındaki sorunu çözebilir misin?'
    );
  });
});
