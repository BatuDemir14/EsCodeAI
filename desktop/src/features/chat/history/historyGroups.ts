import type { ChatSession } from '../../../types/api';

export type HistoryGroupId = 'pinned' | 'today' | 'yesterday' | 'week' | 'older';

export interface HistoryGroup {
  id: HistoryGroupId;
  label: string;
  sessions: ChatSession[];
}

const LABELS: Record<HistoryGroupId, string> = {
  pinned: 'Sabitlenenler',
  today: 'Bugün',
  yesterday: 'Dün',
  week: 'Bu hafta',
  older: 'Daha eski'
};

const ORDER: HistoryGroupId[] = ['pinned', 'today', 'yesterday', 'week', 'older'];

function startOfDay(date: Date): number {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate()).getTime();
}

/**
 * Which date group a session's last activity falls in, by the local calendar: today, yesterday, the five days
 * before (so "this week" is the last seven days) or older. An unreadable date counts as older.
 */
export function dateGroupOf(updatedAtUtc: string, now: Date): Exclude<HistoryGroupId, 'pinned'> {
  const time = new Date(updatedAtUtc).getTime();
  if (Number.isNaN(time)) return 'older';
  const today = startOfDay(now);
  const day = 24 * 60 * 60 * 1000;
  if (time >= today) return 'today';
  if (time >= startOfDay(new Date(today - day / 2))) return 'yesterday';
  if (time >= startOfDay(new Date(today - 6 * day + day / 2))) return 'week';
  return 'older';
}

/**
 * Splits the history into groups: pinned sessions first, then by date. Sessions keep their order inside a
 * group (most recent first); empty groups are left out.
 */
export function groupSessions(sessions: ChatSession[], now: Date = new Date()): HistoryGroup[] {
  const buckets = new Map<HistoryGroupId, ChatSession[]>(ORDER.map((id) => [id, []]));
  for (const session of sessions) {
    const id = session.isPinned ? 'pinned' : dateGroupOf(session.updatedAtUtc, now);
    buckets.get(id)!.push(session);
  }
  return ORDER.filter((id) => buckets.get(id)!.length > 0).map((id) => ({
    id,
    label: LABELS[id],
    sessions: buckets.get(id)!
  }));
}
