import { DayOfWeek } from '../../core/api/models';
import { meetingDaysText, nearestMeeting, stepMeeting } from './scheduled-days';

// Saturday (6) and Tuesday (2). 2026-12-12 is a Saturday, 2026-12-15 a Tuesday.
const days = new Set<DayOfWeek>([6, 2]);
const today = '2026-12-20';

describe('meeting days', () => {
  it('steps to the previous and next meeting day', () => {
    expect(stepMeeting('2026-12-15', -1, days, today)).toBe('2026-12-12');
    expect(stepMeeting('2026-12-12', -1, days, today)).toBe('2026-12-08');
    expect(stepMeeting('2026-12-12', 1, days, today)).toBe('2026-12-15');
    expect(stepMeeting('2026-12-13', 1, days, today)).toBe('2026-12-15');
    expect(stepMeeting('2026-12-15', 1, days, today)).toBe('2026-12-19');
  });

  it('never steps past today', () => {
    expect(stepMeeting('2026-12-19', 1, days, today)).toBeNull();
    expect(stepMeeting('2026-12-20', 1, new Set(), today)).toBeNull();
  });

  it('steps one day at a time without a schedule', () => {
    expect(stepMeeting('2026-12-13', -1, new Set(), today)).toBe('2026-12-12');
    expect(stepMeeting('2026-12-13', 1, new Set(), today)).toBe('2026-12-14');
  });

  it('finds the nearest meeting day, earlier on a tie, never after today', () => {
    expect(nearestMeeting('2026-12-13', days, today)).toBe('2026-12-12');
    expect(nearestMeeting('2026-12-14', days, today)).toBe('2026-12-15');
    expect(nearestMeeting('2026-12-17', days, '2026-12-17')).toBe('2026-12-15');
    expect(nearestMeeting('2026-12-13', new Set(), today)).toBeNull();
  });

  it('names the meeting days from Saturday', () => {
    expect(meetingDaysText(days)).toBe('السبت والثلاثاء');
    expect(meetingDaysText(new Set<DayOfWeek>([0, 6, 3]))).toBe('السبت، الأحد والأربعاء');
    expect(meetingDaysText(new Set<DayOfWeek>([1]))).toBe('الاثنين');
  });
});
