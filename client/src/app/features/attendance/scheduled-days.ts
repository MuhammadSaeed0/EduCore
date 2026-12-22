import { DayOfWeek, Group } from '../../core/api/models';
import { addDays, weekdayOf } from '../../shared/clock';
import { dayNames } from '../../shared/format';

/** The weekdays the group meets on (empty when it has no schedule). */
export function meetingDays(group: Group | null): Set<DayOfWeek> {
  return new Set(group?.schedules.map((s) => s.day) ?? []);
}

/**
 * The group's previous (-1) or next (+1) meeting day from `date`. Without a schedule it is simply
 * the day before or after. A next day after `today` does not count: null then.
 */
export function stepMeeting(
  date: string,
  direction: -1 | 1,
  days: Set<DayOfWeek>,
  today: string,
): string | null {
  let day = addDays(date, direction);
  if (days.size > 0) {
    for (let i = 0; i < 7 && !days.has(weekdayOf(day)); i++) {
      day = addDays(day, direction);
    }
  }
  return day > today ? null : day;
}

/** The meeting day closest to `date`, up to today; the earlier one on a tie. */
export function nearestMeeting(date: string, days: Set<DayOfWeek>, today: string): string | null {
  if (days.size === 0) {
    return null;
  }
  const before = stepMeeting(date, -1, days, today);
  const after = stepMeeting(date, 1, days, today);
  if (!after) {
    return before;
  }
  const gap = (from: string, to: string) =>
    Math.abs(Date.parse(to) - Date.parse(from)) / 86_400_000;
  return before && gap(before, date) <= gap(date, after) ? before : after;
}

/** "السبت والثلاثاء" for the group's meeting days, in week order from Saturday. */
export function meetingDaysText(days: Set<DayOfWeek>): string {
  const order: DayOfWeek[] = [6, 0, 1, 2, 3, 4, 5];
  const names = order.filter((d) => days.has(d)).map((d) => dayNames[d]);
  return names.length <= 1
    ? (names[0] ?? '')
    : `${names.slice(0, -1).join('، ')} و${names[names.length - 1]}`;
}
