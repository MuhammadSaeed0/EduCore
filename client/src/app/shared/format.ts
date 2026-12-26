import { AttendanceStatus, DayOfWeek, MethodLine, PaymentMethod } from '../core/api/models';

/** Western digits in Arabic text (decided for EduCore: clearer next to phone numbers). */
const numberFormat = new Intl.NumberFormat('ar-EG-u-nu-latn', {
  minimumFractionDigits: 0,
  maximumFractionDigits: 2,
});

/** Amounts with piasters always show both digits ("350.50"), whole pounds none ("300"). */
const piastersFormat = new Intl.NumberFormat('ar-EG-u-nu-latn', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

export const dayNames: Record<DayOfWeek, string> = {
  0: 'الأحد',
  1: 'الاثنين',
  2: 'الثلاثاء',
  3: 'الأربعاء',
  4: 'الخميس',
  5: 'الجمعة',
  6: 'السبت',
};

/** Days in the order an Egyptian week is read (Saturday first). */
export const weekOrder: DayOfWeek[] = [6, 0, 1, 2, 3, 4, 5];

/** 30000 → "300 ج.م", 35050 → "350.50 ج.م" */
export function formatMoney(piasters: number): string {
  const format = piasters % 100 === 0 ? numberFormat : piastersFormat;
  return `${format.format(piasters / 100)}\u00a0ج.م`;
}

/** Pounds as typed by a user ("300", "275.5", "٣٠٠") → piasters, or null when not a valid amount. */
export function parseMoney(text: string): number | null {
  const normalized = toWesternDigits(text)
    .trim()
    .replace(/[,،\s]/g, '')
    .replace('٫', '.');
  if (!/^\d+(\.\d{1,2})?$/.test(normalized)) {
    return null;
  }
  const [whole, fraction = ''] = normalized.split('.');
  return Number(whole) * 100 + Number(fraction.padEnd(2, '0'));
}

/** Piasters → the text shown in an amount field ("300", "275.5"). */
export function moneyInput(piasters: number): string {
  const whole = Math.trunc(piasters / 100);
  const fraction = piasters % 100;
  return fraction === 0
    ? String(whole)
    : `${whole}.${String(fraction).padStart(2, '0').replace(/0$/, '')}`;
}

/** "16:30:00" → "4:30 م" */
export function formatTime(time: string): string {
  const [h, m] = time.split(':').map(Number);
  const period = h < 12 ? 'ص' : 'م';
  const hour12 = h % 12 === 0 ? 12 : h % 12;
  // A no-break space: «م» never wraps away from its time on a narrow screen.
  return `${hour12}:${String(m).padStart(2, '0')}\u00a0${period}`;
}

/** "16:30" (from <input type=time>) → "16:30:00"; "16:30:00" passes through. */
export function toApiTime(value: string): string {
  return value.length === 5 ? `${value}:00` : value;
}

/** "16:30:00" → "16:30" for <input type=time>. */
export function toInputTime(value: string): string {
  return value.slice(0, 5);
}

/** "2026-12-13" → "13/12/2026"; empty for null. */
export function formatDate(date: string | null): string {
  if (!date) {
    return '';
  }
  const [year, month, day] = date.slice(0, 10).split('-');
  return `${day}/${month}/${year}`;
}

const longDate = new Intl.DateTimeFormat('ar-EG-u-nu-latn', {
  weekday: 'long',
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  timeZone: 'UTC',
});

/** "2026-12-13" → "الأحد، 13 ديسمبر 2026". */
export function formatLongDate(date: string): string {
  return longDate.format(new Date(`${date.slice(0, 10)}T00:00:00Z`));
}

const cairoDateTime = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Africa/Cairo',
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  hour12: false,
});

/** A UTC time from the server (with or without "Z") → "14/12/2026 16:30", Cairo time. */
export function formatDateTime(utc: string): string {
  const value = /[zZ]|[+-]\d\d:\d\d$/.test(utc) ? utc : `${utc}Z`;
  return cairoDateTime.format(new Date(value)).replace(',', '');
}

export function toWesternDigits(text: string): string {
  return text
    .replace(/[٠-٩]/g, (d) => String(d.charCodeAt(0) - 0x0660))
    .replace(/[۰-۹]/g, (d) => String(d.charCodeAt(0) - 0x06f0));
}

/**
 * Reads a search box as part of a phone number, like the server does: digits of any count
 * (Arabic digits allowed) with spaces, dashes, dots or brackets between them and an optional
 * leading "+"; a leading "+20" or "0020" becomes "0", as phones are stored. Null otherwise.
 */
export function phoneSearchDigits(text: string): string | null {
  const value = toWesternDigits(text.trim());
  if (!/^\+?[\d\s().-]*$/.test(value)) {
    return null;
  }
  let digits = value.replace(/\D/g, '');
  if (value.startsWith('+') && digits.startsWith('20')) {
    digits = '0' + digits.slice(2);
  } else if (digits.startsWith('0020')) {
    digits = '0' + digits.slice(4);
  }
  return digits || null;
}

export function roleName(role: string): string {
  return (
    (
      {
        Manager: 'مدير',
        Employee: 'موظف',
        Teacher: 'مدرس',
        PlatformAdmin: 'مدير المنصة',
        PlatformSuperAdmin: 'صلاحية كاملة',
        PlatformViewer: 'مشاهدة فقط',
      } as Record<string, string>
    )[role] ?? role
  );
}

/** A platform account's level in Arabic (owner, full, centres or viewer). */
export function platformLevelName(level: string): string {
  return (
    (
      {
        owner: 'مالك المنصة',
        full: 'صلاحية كاملة',
        centres: 'إدارة السناتر',
        viewer: 'مشاهدة فقط',
      } as Record<string, string>
    )[level] ?? level
  );
}

/** Plan names in Arabic, by plan code. */
export function planName(code: string): string {
  return (
    ({ basic: 'الأساسية', standard: 'المتوسطة', full: 'الكاملة' } as Record<string, string>)[
      code
    ] ?? code
  );
}

export const centreStatusNames: Record<1 | 2, string> = { 1: 'نشط', 2: 'موقوف' };

/** How a payment was made, in the order the form offers them (cash first, the usual one). */
export const paymentMethodNames: Record<PaymentMethod, string> = {
  1: 'نقدي',
  2: 'فودافون كاش أو محفظة',
  3: 'إنستاباي',
  4: 'تحويل بنكي',
  5: 'طريقة أخرى',
};

export const paymentMethods: PaymentMethod[] = [1, 2, 3, 4, 5];

/** Cash that came in less cash given back, the money in the drawer, from a split by method. */
export function cashPiasters(lines: MethodLine[]): number {
  const cash = lines.find((l) => l.method === 1);
  return cash ? cash.amountPiasters - cash.refundedPiasters : 0;
}

/** The methods that were used, to pay or to give back, in their order. */
export function usedMethods(lines: MethodLine[]): MethodLine[] {
  return lines.filter((l) => l.payments > 0 || l.refundedPiasters > 0);
}

export const attendanceNames: Record<AttendanceStatus, string> = {
  1: 'حاضر',
  2: 'غائب',
  3: 'بعذر',
};

export const monthNames = [
  'يناير',
  'فبراير',
  'مارس',
  'أبريل',
  'مايو',
  'يونيو',
  'يوليو',
  'أغسطس',
  'سبتمبر',
  'أكتوبر',
  'نوفمبر',
  'ديسمبر',
];

/** "2026-12-01" or "2026-12" → "ديسمبر 2026". */
export function formatMonth(value: string): string {
  const [year, month] = value.split('-');
  return `${monthNames[Number(month) - 1]} ${year}`;
}

/** "2026-12" → "2027-01": the month after a 'yyyy-MM' month, in the same form. */
export function nextMonth(month: string): string {
  const [year, m] = month.split('-').map(Number);
  return m === 12 ? `${year + 1}-01` : `${year}-${String(m + 1).padStart(2, '0')}`;
}

/** The forms a counted noun takes: for 1, for 2, after 3–10, after 11–99 and after whole hundreds. */
type CountedNoun = readonly [one: string, two: string, few: string, many: string, hundred: string];

const countedNouns = {
  operations: ['عملية واحدة', 'عمليتان', 'عمليات', 'عملية', 'عملية'],
  charges: ['اشتراك واحد', 'اشتراكان', 'اشتراكات', 'اشتراكًا', 'اشتراك'],
  newCharges: [
    'اشتراك جديد واحد',
    'اشتراكين جديدين',
    'اشتراكات جديدة',
    'اشتراكًا جديدًا',
    'اشتراك جديد',
  ],
  receipts: ['إيصال واحد', 'إيصالان', 'إيصالات', 'إيصالًا', 'إيصال'],
  expenses: ['مصروف واحد', 'مصروفان', 'مصروفات', 'مصروفًا', 'مصروف'],
  students: ['طالب واحد', 'طالبان', 'طلاب', 'طالبًا', 'طالب'],
  guardians: ['ولي أمر واحد', 'وليا أمر', 'أولياء أمور', 'ولي أمر', 'ولي أمر'],
  permissions: ['صلاحية واحدة', 'صلاحيتان', 'صلاحيات', 'صلاحية', 'صلاحية'],
  /** After a preposition: "من طالبين", "في مجموعتين". */
  ofStudents: ['طالب واحد', 'طالبين', 'طلاب', 'طالبًا', 'طالب'],
  inGroups: ['مجموعة واحدة', 'مجموعتين', 'مجموعات', 'مجموعة', 'مجموعة'],
  groups: ['مجموعة واحدة', 'مجموعتان', 'مجموعات', 'مجموعة', 'مجموعة'],
  sessions: ['حصة واحدة', 'حصتان', 'حصص', 'حصة', 'حصة'],
  /** After a verb: "غاب حصتين". */
  ofSessions: ['حصة واحدة', 'حصتين', 'حصص', 'حصة', 'حصة'],
  results: ['نتيجة واحدة', 'نتيجتان', 'نتائج', 'نتيجة', 'نتيجة'],
  days: ['يوم واحد', 'يومان', 'أيام', 'يومًا', 'يوم'],
  codes: ['كود واحد', 'كودان', 'أكواد', 'كودًا', 'كود'],
  centres: ['سنتر واحد', 'سنتران', 'سناتر', 'سنترًا', 'سنتر'],
} satisfies Record<string, CountedNoun>;

/** "اشتراك واحد", "اشتراكان", "3 اشتراكات", "73 اشتراكًا", "100 اشتراك": the noun follows the number. */
export function countOf(count: number, noun: keyof typeof countedNouns): string {
  const [one, two, few, many, hundred] = countedNouns[noun];
  if (count === 1) {
    return one;
  }
  if (count === 2) {
    return two;
  }
  const rest = count % 100;
  return `${count} ${rest >= 11 ? many : rest >= 3 ? few : hundred}`;
}
