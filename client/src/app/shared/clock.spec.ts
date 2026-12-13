import { addDays, isIsoDate, nextMonth, weekdayOf } from './clock';

describe('date helpers', () => {
  it('accepts only real dates written as yyyy-MM-dd', () => {
    expect(isIsoDate('2026-12-13')).toBe(true);
    expect(isIsoDate('2028-02-29')).toBe(true);
    expect(isIsoDate('2026-02-29')).toBe(false);
    expect(isIsoDate('2026-13-01')).toBe(false);
    expect(isIsoDate('13-12-2026')).toBe(false);
    expect(isIsoDate('today')).toBe(false);
  });

  it('moves across months and years', () => {
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
    expect(addDays('2026-03-01', -1)).toBe('2026-02-28');
  });

  it('gives the day of the week with Sunday as 0', () => {
    expect(weekdayOf('2026-12-13')).toBe(0);
    expect(weekdayOf('2026-12-12')).toBe(6);
  });

  it('moves to the next month across a year', () => {
    expect(nextMonth('2026-12')).toBe('2027-01');
    expect(nextMonth('2026-09')).toBe('2026-10');
  });
});
