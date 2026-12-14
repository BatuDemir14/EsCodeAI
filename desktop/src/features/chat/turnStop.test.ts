import { describe, expect, it } from 'vitest';
import { canContinueAfterStop, describeTurnStop } from './turnStop';

const BACKEND_REASONS = [
  'round_limit',
  'tool_call_limit',
  'repeated_tool_call',
  'repeated_failure',
  'tool_failures',
  'denied_tools',
  'file_oscillation',
  'no_progress',
  'plan_not_executed',
  'empty_response'
];

describe('describeTurnStop', () => {
  it('is null for a turn that ended on its own', () => {
    expect(describeTurnStop(null)).toBeNull();
    expect(describeTurnStop(undefined)).toBeNull();
    expect(describeTurnStop('')).toBeNull();
  });

  it('has its own Turkish text for every reason the backend sends', () => {
    const titles = BACKEND_REASONS.map((reason) => describeTurnStop(reason)?.title);

    expect(titles.every((title) => typeof title === 'string' && title.length > 0)).toBe(true);
    expect(new Set(titles).size).toBe(BACKEND_REASONS.length);
    expect(titles).not.toContain('Tur erken durduruldu');
  });

  it('falls back to a generic text for a reason it does not know', () => {
    expect(describeTurnStop('something_new')).toMatchObject({ title: 'Tur erken durduruldu', canContinue: false });
  });

  it('offers to continue only after a spent budget, never after a detected loop', () => {
    const continuable = BACKEND_REASONS.filter((reason) => describeTurnStop(reason)?.canContinue);

    expect(continuable).toEqual(['round_limit', 'tool_call_limit']);
  });

  it('does not offer to continue in read-only modes, whose turn already answered', () => {
    const info = describeTurnStop('round_limit')!;

    expect(canContinueAfterStop(info, 'agent')).toBe(true);
    expect(canContinueAfterStop(info, 'plan')).toBe(false);
    expect(canContinueAfterStop(info, 'ask')).toBe(false);
    expect(canContinueAfterStop(describeTurnStop('no_progress')!, 'agent')).toBe(false);
  });
});
