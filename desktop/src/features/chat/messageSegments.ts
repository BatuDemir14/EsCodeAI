export interface MessageSegment {
  type: 'text' | 'code';
  text: string;
  lang?: string;
  /** True for a fenced block whose closing fence has not arrived yet (still streaming). */
  unclosed?: boolean;
}

/** Splits assistant message content into prose and fenced code segments (``` fences). */
export function splitMessageSegments(content: string): MessageSegment[] {
  const segments: MessageSegment[] = [];
  let cursor = 0;

  while (cursor < content.length) {
    const startFence = content.indexOf('```', cursor);
    if (startFence === -1) {
      segments.push({ type: 'text', text: content.slice(cursor) });
      break;
    }
    if (startFence > cursor) {
      segments.push({ type: 'text', text: content.slice(cursor, startFence) });
    }
    const afterStart = startFence + 3;
    const endFence = content.indexOf('```', afterStart);

    if (endFence === -1) {
      const rawInner = content.slice(afterStart);
      const nl = rawInner.indexOf('\n');
      const lang = nl >= 0 ? rawInner.slice(0, nl).trim() : 'code';
      const code = nl >= 0 ? rawInner.slice(nl + 1) : '';
      segments.push({ type: 'code', lang, text: code, unclosed: true });
      break;
    } else {
      const rawInner = content.slice(afterStart, endFence);
      const nl = rawInner.indexOf('\n');
      const lang = nl >= 0 ? rawInner.slice(0, nl).trim() : 'code';
      const code = nl >= 0 ? rawInner.slice(nl + 1) : rawInner;
      segments.push({ type: 'code', lang, text: code });
      cursor = endFence + 3;
    }
  }
  return segments;
}
