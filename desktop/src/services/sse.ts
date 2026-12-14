/**
 * Splits a raw SSE text buffer into complete `data:` payloads.
 * Returns the parsed JSON events and the unconsumed remainder (an incomplete trailing block).
 * Blocks that are not `data:` lines or contain invalid JSON are skipped.
 */
export function parseSseBuffer<T>(buffer: string): { events: T[]; rest: string } {
  const events: T[] = [];
  let rest = buffer;
  let sepIdx: number;
  while ((sepIdx = rest.indexOf('\n\n')) !== -1) {
    const block = rest.slice(0, sepIdx).trim();
    rest = rest.slice(sepIdx + 2);
    if (!block.startsWith('data:')) continue;
    const rawJson = block.slice('data:'.length).trim();
    if (!rawJson) continue;
    try {
      events.push(JSON.parse(rawJson) as T);
    } catch {
      // ignore malformed / partial payload
    }
  }
  return { events, rest };
}

/** Reads a fetch Response body as an SSE stream and invokes `onEvent` for each JSON `data:` payload. */
export async function readSseStream<T>(body: ReadableStream<Uint8Array>, onEvent: (evt: T) => void): Promise<void> {
  const reader = body.getReader();
  const decoder = new TextDecoder();
  let buffer = '';
  while (true) {
    const { value, done } = await reader.read();
    if (done) break;
    buffer += decoder.decode(value, { stream: true });
    const parsed = parseSseBuffer<T>(buffer);
    buffer = parsed.rest;
    parsed.events.forEach(onEvent);
  }
}
