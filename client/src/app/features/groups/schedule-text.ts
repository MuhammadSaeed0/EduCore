import { Schedule } from '../../core/api/models';
import { dayNames, formatTime, weekOrder } from '../../shared/format';

/** "السبت 4:00 م - 6:00 م، الاثنين 5:00 م - 7:00 م" in week order (Saturday first). */
export function scheduleText(schedules: Schedule[]): string {
  return [...schedules]
    .sort(
      (a, b) =>
        weekOrder.indexOf(a.day) - weekOrder.indexOf(b.day) ||
        a.startTime.localeCompare(b.startTime),
    )
    .map((s) => `${dayNames[s.day]} ${formatTime(s.startTime)} - ${formatTime(s.endTime)}`)
    .join('، ');
}
