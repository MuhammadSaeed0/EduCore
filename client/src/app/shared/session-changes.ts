import { Schedule, SessionChange } from '../core/api/models';
import { weekdayOf } from './clock';
import { formatDate, formatTime } from './format';

/** The part of a group its sessions are worked out from. */
export interface ScheduledGroup {
  id: number;
  schedules: Schedule[];
}

/** One session of a group on a date: from its schedule (perhaps cancelled), or a make-up. */
export interface DaySession {
  /** "HH:mm:ss" */
  startTime: string;
  endTime: string;
  cancelled: SessionChange | null;
  makeUp: SessionChange | null;
}

export const isCancelled = (change: SessionChange): boolean => change.kind === 1;

/** The group's sessions on a date, earliest first; cancelled ones are kept, and marked. */
export function sessionsOn(
  group: ScheduledGroup,
  date: string,
  changes: readonly SessionChange[],
): DaySession[] {
  const own = changes.filter((c) => c.groupId === group.id && c.date === date);
  const cancelled = own.find(isCancelled) ?? null;
  const day = weekdayOf(date);
  return [
    ...group.schedules
      .filter((s) => s.day === day)
      .map((s) => ({ startTime: s.startTime, endTime: s.endTime, cancelled, makeUp: null })),
    ...own
      .filter((c) => !isCancelled(c))
      .map((c) => ({ startTime: c.startTime!, endTime: c.endTime!, cancelled: null, makeUp: c })),
  ].sort((a, b) => a.startTime.localeCompare(b.startTime));
}

/** "17/12/2026، 5:00 م - 6:30 م" for a make-up; the date alone for a cancelled session. */
export function changeWhen(change: SessionChange): string {
  return change.startTime && change.endTime
    ? `${formatDate(change.date)}، ${formatTime(change.startTime)} - ${formatTime(change.endTime)}`
    : formatDate(change.date);
}
