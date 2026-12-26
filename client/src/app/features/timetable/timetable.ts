import { DayOfWeek, Group, SessionChange } from '../../core/api/models';
import { weekdayOf } from '../../shared/clock';
import { weekOrder } from '../../shared/format';
import { isCancelled } from '../../shared/session-changes';

/** One weekly session of a group, as the timetable shows it. */
export interface Slot {
  /** Unique per group and session time. */
  key: string;
  groupId: number;
  groupName: string;
  teacherId: number;
  teacherName: string;
  gradeId: number;
  gradeName: string;
  subjectId: number;
  subjectName: string;
  day: DayOfWeek;
  /** "HH:mm:ss" */
  start: string;
  /** "HH:mm:ss" */
  end: string;
  /** Why this week's session is cancelled; undefined when it is held. */
  cancelled?: string;
  /** A one-off session, not part of the weekly schedule. */
  makeUp?: true;
}

/** The same teacher booked twice at once on a day. */
export interface Conflict {
  teacherId: number;
  teacherName: string;
  day: DayOfWeek;
  first: Slot;
  second: Slot;
}

export interface TimetableFilter {
  teacherId: number | null;
  gradeId: number | null;
  subjectId: number | null;
}

/** "16:30:00" → 990 */
export function minutesOf(time: string): number {
  const [h, m] = time.split(':').map(Number);
  return h * 60 + m;
}

/** Saturday first, then by start time, then by group name. */
function compareSlots(a: Slot, b: Slot): number {
  return (
    weekOrder.indexOf(a.day) - weekOrder.indexOf(b.day) ||
    a.start.localeCompare(b.start) ||
    a.end.localeCompare(b.end) ||
    a.groupName.localeCompare(b.groupName, 'ar')
  );
}

/** Every session of every group, in the order the week is read. */
export function slotsOf(groups: Group[]): Slot[] {
  return groups
    .flatMap((g) =>
      g.schedules.map((s) => ({
        key: `${g.id}-${s.day}-${s.startTime}`,
        groupId: g.id,
        groupName: g.name,
        teacherId: g.teacherId,
        teacherName: g.teacherName,
        gradeId: g.gradeId,
        gradeName: g.gradeName,
        subjectId: g.subjectId,
        subjectName: g.subjectName,
        day: s.day,
        start: s.startTime,
        end: s.endTime,
      })),
    )
    .sort(compareSlots);
}

/**
 * One week's sessions: the usual ones, marked where this week's are cancelled, and its make-ups.
 * `groups` are the ones on the timetable; `dateOf` gives the week's date of a weekday.
 */
export function slotsInWeek(
  groups: Group[],
  changes: readonly SessionChange[],
  dateOf: (day: DayOfWeek) => string,
): Slot[] {
  const reasons = new Map(
    changes.filter(isCancelled).map((c) => [`${c.groupId} ${c.date}`, c.reason ?? '']),
  );
  const usual = slotsOf(groups).map((slot) => {
    const cancelled = reasons.get(`${slot.groupId} ${dateOf(slot.day)}`);
    return cancelled === undefined ? slot : { ...slot, cancelled };
  });
  const makeUps = changes
    .filter((c) => !isCancelled(c))
    .flatMap((c) => {
      const group = groups.find((g) => g.id === c.groupId);
      const slot = { day: weekdayOf(c.date), startTime: c.startTime!, endTime: c.endTime! };
      return group
        ? slotsOf([{ ...group, schedules: [slot] }]).map((s) => ({
            ...s,
            key: `m-${c.id}`,
            makeUp: true as const,
          }))
        : [];
    });
  return [...usual, ...makeUps].sort(compareSlots);
}

/** Pairs of sessions where one teacher is booked twice at once (touching ends do not count;
 * nor do cancelled sessions). */
export function findConflicts(slots: Slot[]): Conflict[] {
  const sorted = slots.filter((s) => s.cancelled === undefined).sort(compareSlots);
  const conflicts: Conflict[] = [];
  for (let i = 0; i < sorted.length; i++) {
    for (let j = i + 1; j < sorted.length; j++) {
      const a = sorted[i];
      const b = sorted[j];
      // Later sessions of the day start later still: none of them overlaps a either.
      if (b.day !== a.day || minutesOf(b.start) >= minutesOf(a.end)) {
        break;
      }
      if (a.teacherId === b.teacherId) {
        conflicts.push({
          teacherId: a.teacherId,
          teacherName: a.teacherName,
          day: a.day,
          first: a,
          second: b,
        });
      }
    }
  }
  return conflicts;
}

export function matches(slot: Slot, filter: TimetableFilter): boolean {
  return (
    (filter.teacherId === null || slot.teacherId === filter.teacherId) &&
    (filter.gradeId === null || slot.gradeId === filter.gradeId) &&
    (filter.subjectId === null || slot.subjectId === filter.subjectId)
  );
}

/** The hours (0–23) at which at least one session starts, earliest first. */
export function startHours(slots: Slot[]): number[] {
  return [...new Set(slots.map((s) => Math.floor(minutesOf(s.start) / 60)))].sort((a, b) => a - b);
}

/** The distinct choices for a filter, by name. */
export function choices(
  slots: Slot[],
  id: (s: Slot) => number,
  name: (s: Slot) => string,
): { id: number; name: string }[] {
  const seen = new Map<number, string>();
  for (const s of slots) {
    seen.set(id(s), name(s));
  }
  return [...seen]
    .map(([key, value]) => ({ id: key, name: value }))
    .sort((a, b) => a.name.localeCompare(b.name, 'ar'));
}
