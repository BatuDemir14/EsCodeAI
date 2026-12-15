import { describe, expect, it } from 'vitest';
import { parseSseBuffer, readSseStream } from './sse';

describe('parseSseBuffer', () => {
  it('parses complete data blocks and returns the incomplete remainder', () => {
    const { events, rest } = parseSseBuffer<{ n: number }>('data: {"n":1}\n\ndata: {"n":2}\n\ndata: {"n"');
    expect(events).toEqual([{ n: 1 }, { n: 2 }]);
    expect(rest).toBe('data: {"n"');
  });

  it('skips comments, empty payloads and malformed JSON', () => {
    const { events, rest } = parseSseBuffer(': ping\n\ndata:\n\ndata: {oops}\n\ndata: {"ok":true}\n\n');
    expect(events).toEqual([{ ok: true }]);
    expect(rest).toBe('');
  });
});

describe('readSseStream', () => {
  it('reassembles events that are split across network chunks', async () => {
    const encoder = new TextEncoder();
    const chunks = ['data: {"type":"del', 'ta","text":"hi"}\n', '\ndata: {"type":"done"}\n\n'];
    const body = new ReadableStream<Uint8Array>({
      start(controller) {
        chunks.forEach((c) => controller.enqueue(encoder.encode(c)));
        controller.close();
      }
    });
    const seen: unknown[] = [];
    await readSseStream(body, (evt) => seen.push(evt));
    expect(seen).toEqual([{ type: 'delta', text: 'hi' }, { type: 'done' }]);
  });
});
