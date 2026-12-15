import { describe, expect, it } from 'vitest';
import { makeSession } from '../../../test/factories';
import { dateGroupOf, groupSessions } from './historyGroups';

// Monday 15 December 2026, 10:00 local time.
const now = new Date(2026, 11, 15, 10, 0, 0);
const at = (day: number, hour = 12) => new Date(2026, 11, day, hour, 0, 0).toISOString();

describe('history date groups', () => {
  it('sorts the last activity into today, yesterday, this week (last seven days) and older', () => {
    expect(dateGroupOf(at(15, 0), now)).toBe('today');
    expect(dateGroupOf(at(14, 23), now)).toBe('yesterday');
    expect(dateGroupOf(at(14, 0), now)).toBe('yesterday');
    expect(dateGroupOf(at(13), now)).toBe('week');
    expect(dateGroupOf(at(9, 0), now)).toBe('week');
    expect(dateGroupOf(at(8, 23), now)).toBe('older');
    expect(dateGroupOf('not a date', now)).toBe('older');
  });

  it('puts pinned sessions first whatever their date, keeps the order inside a group and drops empty groups', () => {
    const sessions = [
      makeSession({ id: 'today-1', updatedAtUtc: at(15, 9) }),
      makeSession({ id: 'today-2', updatedAtUtc: at(15, 8) }),
      makeSession({ id: 'old-pinned', updatedAtUtc: at(1), isPinned: true }),
      makeSession({ id: 'yesterday', updatedAtUtc: at(14) }),
      makeSession({ id: 'old', updatedAtUtc: at(2) })
    ];

    const groups = groupSessions(sessions, now);

    expect(groups.map((g) => [g.label, g.sessions.map((s) => s.id)])).toEqual([
      ['Sabitlenenler', ['old-pinned']],
      ['Bugün', ['today-1', 'today-2']],
      ['Dün', ['yesterday']],
      ['Daha eski', ['old']]
    ]);
  });
});
