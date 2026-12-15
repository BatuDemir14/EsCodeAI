import { describe, expect, it } from 'vitest';
import { parseSseBuffer } from './sse';

interface StreamEvent {
  type: string;
  text?: string;
}

/** Feeds network chunks through the parser the way `readSseStream` does, carrying the remainder forward. */
function feed(chunks: string[]): StreamEvent[] {
  const seen: StreamEvent[] = [];
  let buffer = '';
  for (const chunk of chunks) {
    const parsed = parseSseBuffer<StreamEvent>(buffer + chunk);
    buffer = parsed.rest;
    seen.push(...parsed.events);
  }
  return seen;
}

describe('SSE parser', () => {
  it('parses a single complete event', () => {
    const { events, rest } = parseSseBuffer<StreamEvent>('data: {"type":"delta","text":"merhaba"}\n\n');

    expect(events).toEqual([{ type: 'delta', text: 'merhaba' }]);
    expect(rest).toBe('');
  });

  it('holds back an event split into two chunks until the second chunk arrives', () => {
    const first = parseSseBuffer<StreamEvent>('data: {"type":"delta","te');
    expect(first.events).toEqual([]);
    expect(first.rest).toBe('data: {"type":"delta","te');

    const second = parseSseBuffer<StreamEvent>(first.rest + 'xt":"hi"}\n\n');
    expect(second.events).toEqual([{ type: 'delta', text: 'hi' }]);
    expect(second.rest).toBe('');
  });

  it('reassembles an event whose blank-line terminator is split across chunks', () => {
    expect(feed(['data: {"type":"done"}\n', '\n'])).toEqual([{ type: 'done' }]);
  });

  it('drops an event with malformed JSON and keeps parsing the events after it', () => {
    const { events, rest } = parseSseBuffer<StreamEvent>(
      'data: {"type":"delta",,}\n\ndata: not json\n\ndata: {"type":"done"}\n\n'
    );

    expect(events).toEqual([{ type: 'done' }]);
    expect(rest).toBe('');
  });
});
