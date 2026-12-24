/**
 * What an employee account may do on top of reading the centre's lists. Managers have every
 * permission. The keys match the server's; the server checks each request whatever the screen shows.
 */
export const Permission = {
  payments: 'payments',
  voidReceipts: 'void_receipts',
  discounts: 'discounts',
  attendance: 'attendance',
  exams: 'exams',
  students: 'students',
  groups: 'groups',
  expenses: 'expenses',
  financeReports: 'finance_reports',
  auditLog: 'audit_log',
} as const;

export type PermissionKey = (typeof Permission)[keyof typeof Permission];

export interface PermissionInfo {
  key: PermissionKey;
  name: string;
  /** What it opens, in one line for the manager choosing. */
  hint: string;
}

/** In the order the staff page lists them. */
export const permissionList: readonly PermissionInfo[] = [
  { key: Permission.payments, name: 'تسجيل الدفع', hint: 'يسجل دفعات الطلاب ويطبع الإيصال' },
  { key: Permission.voidReceipts, name: 'إلغاء إيصال', hint: 'يلغي إيصالًا مسجلًا بسبب' },
  { key: Permission.discounts, name: 'الخصومات', hint: 'يعمل خصمًا على اشتراك طالب' },
  { key: Permission.attendance, name: 'الحضور', hint: 'يسجل الحضور بالقائمة وبالكارت' },
  {
    key: Permission.exams,
    name: 'الامتحانات والدرجات',
    hint: 'يضيف امتحانًا ويعدله ويدخل الدرجات',
  },
  {
    key: Permission.students,
    name: 'الطلاب: إضافة وتعديل',
    hint: 'يضيف طالبًا ويعدله ويسجله في مجموعة',
  },
  { key: Permission.groups, name: 'المجموعات', hint: 'ينشئ مجموعة ويعدلها ويؤرشفها' },
  { key: Permission.expenses, name: 'المصروفات', hint: 'يشوف المصروفات ويسجلها ويلغيها' },
  {
    key: Permission.financeReports,
    name: 'التقارير المالية',
    hint: 'التقرير الشهري وصافي الربح ومصروفات اليوم وتصدير قوائم الفلوس',
  },
  {
    key: Permission.auditLog,
    name: 'سجل العمليات',
    hint: 'يشوف كل العمليات المسجلة، ومنها مبالغ الفلوس',
  },
];

/** What a new employee gets: the front desk. */
export const frontDesk: readonly PermissionKey[] = [
  Permission.payments,
  Permission.attendance,
  Permission.exams,
  Permission.students,
];

export function permissionName(key: string): string {
  return permissionList.find((p) => p.key === key)?.name ?? key;
}
