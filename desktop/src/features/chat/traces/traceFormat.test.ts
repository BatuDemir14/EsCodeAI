import { describe, expect, it } from 'vitest';
import { buildTimeline, formatCost, formatMs, percent } from './traceFormat';
import { makeTrace } from '../../../test/traceFixtures';

describe('traceFormat', () => {
  it('orders model calls, tool calls and events by start time', () => {
    const rows = buildTimeline(makeTrace());
    expect(rows.map((r) => r.kind)).toEqual(['event', 'model', 'tool', 'tool', 'model', 'event']);
  });

  it('formats durations, costs and percentages in Turkish', () => {
    expect(formatMs(850)).toBe('850 ms');
    expect(formatMs(1500)).toBe('1,5 sn');
    expect(formatCost(null)).toBe('maliyet bilinmiyor');
    expect(formatCost(0.0042)).toBe('$0.0042');
    expect(percent(1, 4)).toBe('25');
  });
});
