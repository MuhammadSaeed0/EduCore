import {
  formatDate,
  formatMoney,
  formatTime,
  moneyInput,
  nextMonth,
  parseMoney,
  phoneSearchDigits,
  planName,
  platformLevelName,
  roleName,
  toApiTime,
  toInputTime,
  toWesternDigits,
} from './format';

describe('format', () => {
  it('formats piasters as pounds with western digits', () => {
    expect(formatMoney(30000)).toBe('300\u00a0ج.م');
    expect(formatMoney(27550)).toBe('275.50\u00a0ج.م');
    expect(formatMoney(35005)).toBe('350.05\u00a0ج.م');
    expect(formatMoney(150050)).toBe('1,500.50\u00a0ج.م');
    expect(formatMoney(-220050)).toBe('\u200e-2,200.50\u00a0ج.م');
    expect(formatMoney(0)).toBe('0\u00a0ج.م');
  });

  it('parses amounts typed in pounds', () => {
    expect(parseMoney('300')).toBe(30000);
    expect(parseMoney(' 275.5 ')).toBe(27550);
    expect(parseMoney('275.05')).toBe(27505);
    expect(parseMoney('٣٠٠')).toBe(30000);
    expect(parseMoney('1,250')).toBe(125000);
    expect(parseMoney('0')).toBe(0);
  });

  it('rejects amounts that are not valid', () => {
    for (const text of ['', 'abc', '-5', '1.234', '1.', '.5']) {
      expect(parseMoney(text)).toBeNull();
    }
  });

  it('turns piasters back into the text of an amount field', () => {
    expect(moneyInput(30000)).toBe('300');
    expect(moneyInput(27550)).toBe('275.5');
    expect(moneyInput(27505)).toBe('275.05');
    for (const piasters of [0, 1, 99, 100, 27550, 27505, 10000000]) {
      expect(parseMoney(moneyInput(piasters))).toBe(piasters);
    }
  });

  it('formats times in 12-hour Arabic form', () => {
    expect(formatTime('16:30:00')).toBe('4:30\u00a0م');
    expect(formatTime('09:05:00')).toBe('9:05\u00a0ص');
    expect(formatTime('00:00:00')).toBe('12:00\u00a0ص');
    expect(formatTime('12:15:00')).toBe('12:15\u00a0م');
  });

  it('converts between input and API times', () => {
    expect(toApiTime('16:30')).toBe('16:30:00');
    expect(toApiTime('16:30:00')).toBe('16:30:00');
    expect(toInputTime('16:30:00')).toBe('16:30');
  });

  it('converts Arabic-Indic and Eastern Arabic-Indic digits', () => {
    expect(toWesternDigits('٠١٢٣٤٥٦٧٨٩')).toBe('0123456789');
    expect(toWesternDigits('۰۱۲۳۴۵۶۷۸۹')).toBe('0123456789');
  });

  it('reads a search as part of a phone only when it is digits', () => {
    expect(phoneSearchDigits('262')).toBe('262');
    expect(phoneSearchDigits('٠١١٢')).toBe('0112');
    expect(phoneSearchDigits(' 0112 093-9262 ')).toBe('01120939262');
    expect(phoneSearchDigits('(0112) 093.9262')).toBe('01120939262');
    expect(phoneSearchDigits('+20 112 09')).toBe('011209');
    expect(phoneSearchDigits('00201120939262')).toBe('01120939262');
    for (const text of ['أحمد', 'أحمد 0112', '01+12', ' - ', '']) {
      expect(phoneSearchDigits(text)).toBeNull();
    }
  });

  it('formats API dates as day/month/year', () => {
    expect(formatDate('2026-12-03')).toBe('03/12/2026');
    expect(formatDate(null)).toBe('');
  });

  it('names the platform levels and roles in Arabic', () => {
    expect(['owner', 'full', 'centres', 'viewer'].map((l) => platformLevelName(l))).toEqual([
      'مالك المنصة',
      'صلاحية كاملة',
      'إدارة السناتر',
      'مشاهدة فقط',
    ]);
    expect(roleName('PlatformSuperAdmin')).toBe('صلاحية كاملة');
    expect(roleName('PlatformViewer')).toBe('مشاهدة فقط');
  });

  it('names the plans in Arabic', () => {
    expect(['basic', 'standard', 'full'].map(planName)).toEqual([
      'الأساسية',
      'المتوسطة',
      'الكاملة',
    ]);
  });

  it('gives the next month, across the year end', () => {
    expect(nextMonth('2026-03')).toBe('2026-04');
    expect(nextMonth('2026-09')).toBe('2026-10');
    expect(nextMonth('2026-12')).toBe('2027-01');
  });
});
