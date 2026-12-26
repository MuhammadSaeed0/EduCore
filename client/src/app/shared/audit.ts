import { AuditArea, AuditItem, PaymentMethod } from '../core/api/models';
import { featureNames } from '../core/features';
import { formatScore } from '../core/api/exams.api';
import { expenseCategoryName } from '../core/api/expenses.api';
import { PayKind, PayRule, describeRule } from '../core/api/payroll.api';
import {
  centreStatusNames,
  formatDate,
  formatMoney,
  formatMonth,
  formatTime,
  planName,
  roleName,
  countOf,
  paymentMethodNames,
} from './format';
import { permissionName } from '../core/permissions';
import { siblingDiscountValue } from './sibling-discount';
import { themes } from '../core/theme.service';

export const auditAreaNames: Record<AuditArea, string> = {
  payments: 'المدفوعات',
  charges: 'الاشتراكات',
  books: 'إقفال الشهور',
  expenses: 'المصروفات',
  exams: 'الامتحانات',
  payroll: 'مرتبات المدرسين',
  students: 'الطلاب والمجموعات',
  settings: 'الإعدادات',
  platform: 'إدارة المنصة',
};

/** Every action the server records; exported so tests can check each one is described. */
export const actionNames: Record<string, string> = {
  'payments.created': 'تسجيل دفعة',
  'payments.voided': 'إلغاء دفعة',
  'payments.refunded': 'رد مبلغ من دفعة',
  'payments.reminder_sent': 'تذكير بالدفع على واتساب',
  'charges.generated': 'إنشاء اشتراكات الشهر',
  'expenses.created': 'تسجيل مصروف',
  'expenses.voided': 'إلغاء مصروف',
  'exams.created': 'إضافة امتحان',
  'exams.updated': 'تعديل امتحان',
  'exams.deleted': 'حذف امتحان',
  'exams.results_saved': 'تسجيل درجات امتحان',
  'payroll.rule_set': 'تعديل طريقة حساب مدرس',
  'payroll.rule_change_cancelled': 'إلغاء تغيير مقرر في طريقة حساب مدرس',
  'payroll.payout_created': 'صرف لمدرس',
  'payroll.payout_voided': 'إلغاء صرف لمدرس',
  'charges.discount_set': 'تعديل خصم',
  'charges.sibling_discount_set': 'تعديل خصم الإخوة',
  'charges.sibling_discount_student_set': 'خصم الإخوة لطالب',
  'alerts.settings_set': 'تعديل إعدادات التنبيهات',
  'books.month_closed': 'إقفال شهر',
  'books.month_reopened': 'إعادة فتح شهر',
  'students.student_created': 'إضافة طالب',
  'students.student_updated': 'تعديل بيانات طالب',
  'students.student_archived': 'أرشفة طالب',
  'students.student_restored': 'استعادة طالب',
  'students.students_imported': 'استيراد طلاب من ملف',
  'students.teacher_created': 'إضافة مدرس',
  'students.group_created': 'إضافة مجموعة',
  'students.group_archived': 'أرشفة مجموعة',
  'students.group_restored': 'استعادة مجموعة',
  'students.enrolled': 'تسجيل طالب في مجموعة',
  'students.enrollment_ended': 'إنهاء اشتراك طالب في مجموعة',
  'students.waiting_added': 'إضافة لقائمة الانتظار',
  'students.waiting_removed': 'حذف من قائمة الانتظار',
  'students.attendance_saved': 'تسجيل الحضور',
  'students.attendance_scanned': 'حضور بالكارت',
  'students.session_cancelled': 'إلغاء حصة',
  'students.session_make_up_added': 'إضافة حصة تعويضية',
  'students.session_change_undone': 'التراجع عن إلغاء أو تعويض حصة',
  'students.absence_reminder_sent': 'تذكير بالغياب على واتساب',
  'students.report_link_created': 'إرسال رابط تقرير شهري',
  'students.report_link_revoked': 'إيقاف رابط تقرير شهري',
  'settings.feature_set': 'تغيير ميزة',
  'settings.password_changed': 'تغيير كلمة المرور',
  'settings.branding_set': 'تعديل شكل السنتر',
  'settings.reminder_template_set': 'تعديل رسالة التذكير بالدفع',
  'settings.logo_set': 'رفع الشعار',
  'settings.logo_removed': 'حذف الشعار',
  'settings.login_image_set': 'رفع صورة صفحة الدخول',
  'settings.login_image_removed': 'حذف صورة صفحة الدخول',
  'settings.staff_added': 'إضافة حساب',
  'settings.staff_updated': 'تعديل بيانات حساب',
  'settings.staff_removed': 'حذف حساب',
  'settings.staff_role_set': 'تغيير صلاحية حساب',
  'settings.staff_deactivated': 'إيقاف حساب',
  'settings.staff_reactivated': 'تفعيل حساب',
  'settings.staff_password_set': 'إعادة تعيين كلمة مرور حساب',
  'settings.staff_permissions_set': 'تغيير صلاحيات موظف',
  'settings.staff_master_set': 'تغيير المدير الماستر',
  'settings.staff_title_set': 'تغيير وظيفة موظف',
  'settings.staff_title_added': 'إضافة وظيفة',
  'settings.staff_title_updated': 'تعديل وظيفة',
  'settings.staff_title_removed': 'حذف وظيفة',
  'settings.teacher_account_added': 'إضافة حساب مدرس',
  'settings.teacher_account_removed': 'حذف حساب مدرس',
  'settings.teacher_account_deactivated': 'إيقاف حساب مدرس',
  'settings.teacher_account_reactivated': 'تفعيل حساب مدرس',
  'settings.teacher_account_password_set': 'إعادة تعيين كلمة مرور مدرس',
  'settings.teacher_account_phones_set': 'إظهار أرقام الطلاب لمدرس',
  'settings.data_exported': 'تنزيل نسخة من بيانات السنتر',
  'settings.list_exported': 'تصدير قائمة إلى Excel',
  'platform.centre_created': 'إنشاء السنتر',
  'platform.centre_updated': 'تعديل بيانات السنتر',
  'platform.status_set': 'تغيير حالة السنتر',
  'platform.plan_set': 'تغيير الخطة',
  'platform.domain_added': 'إضافة نطاق',
  'platform.domain_removed': 'حذف نطاق',
  'platform.domain_primary_set': 'تعيين النطاق الأساسي',
  'platform.manager_added': 'إضافة مدير',
  'platform.manager_updated': 'تعديل بيانات مدير',
  'platform.manager_deactivated': 'إيقاف مدير',
  'platform.manager_reactivated': 'تفعيل مدير',
  'platform.manager_removed': 'حذف مدير',
  'platform.manager_password_set': 'إعادة تعيين كلمة مرور مدير',
  'platform.manager_owner_set': 'تعيين المدير الماستر الأساسي',
  'platform.limit_set': 'تغيير حد',
  'platform.backup_taken': 'نسخة احتياطية من المنصة',
  'platform.billing_period_added': 'إضافة فترة اشتراك',
  'platform.billing_period_updated': 'تعديل فترة اشتراك',
  'platform.billing_period_removed': 'حذف فترة اشتراك',
  'platform.billing_payment_added': 'تسجيل دفعة من السنتر',
  'platform.billing_payment_removed': 'حذف دفعة من السنتر',
  'platform.billing_reminder_sent': 'تذكير بتجديد الاشتراك',
  'platform.billing_settings_set': 'تعديل بيانات إيصالات السناتر ورسالة التجديد',
  'platform.account_added': 'إضافة حساب منصة',
  'platform.account_updated': 'تعديل حساب منصة',
  'platform.account_deactivated': 'إيقاف حساب منصة',
  'platform.account_reactivated': 'تفعيل حساب منصة',
  'platform.account_removed': 'حذف حساب منصة',
  'platform.account_password_set': 'إعادة تعيين كلمة مرور حساب منصة',
  'platform.offline_key_set': 'حفظ مفتاح أكواد النسخة الأوفلاين',
  'platform.offline_key_removed': 'حذف مفتاح أكواد النسخة الأوفلاين',
  'platform.offline_code_made': 'عمل كود تفعيل للنسخة الأوفلاين',
  'platform.offline_codes_imported': 'استيراد أكواد تفعيل النسخة الأوفلاين',
  'platform.offline_package_set': 'رفع ملف النسخة الأوفلاين',
};

export function auditActionName(action: string): string {
  return actionNames[action] ?? action;
}

/** The lists a centre exports to Excel, by the name the server records. */
const exportListNames: Record<string, string> = {
  students: 'الطلاب',
  payments: 'المدفوعات',
  charges: 'الاشتراكات',
  overdue: 'المتأخرات',
  absences: 'الغياب',
  expenses: 'المصروفات',
  payroll: 'مرتبات المدرسين',
  audit: 'سجل العمليات',
};

type Details = Record<string, unknown>;

function parse(details: string | null): Details {
  if (!details) {
    return {};
  }
  try {
    const value: unknown = JSON.parse(details);
    return value && typeof value === 'object' ? (value as Details) : {};
  } catch {
    return {};
  }
}

const text = (value: unknown): string =>
  typeof value === 'string' || typeof value === 'number' ? String(value) : '';
const money = (value: unknown): string => (typeof value === 'number' ? formatMoney(value) : '');
const count = (value: unknown, noun: Parameters<typeof countOf>[1]): string =>
  typeof value === 'number' ? countOf(value, noun) : '';
const score = (value: unknown): string => (typeof value === 'number' ? formatScore(value) : '');
const withReason = (line: string, reason: unknown): string =>
  text(reason) ? `${line}، السبب: ${text(reason)}` : line;

const ruleOf = (d: Details): PayRule | null =>
  typeof d['kind'] === 'number'
    ? {
        kind: d['kind'] as PayKind,
        percentBasisPoints:
          typeof d['percentBasisPoints'] === 'number' ? d['percentBasisPoints'] : null,
        amountPiasters: typeof d['amountPiasters'] === 'number' ? d['amountPiasters'] : null,
      }
    : null;

/** The student fields an edit can change, by the name the server records. */
const studentFields: Record<string, string> = {
  fullName: 'الاسم',
  phone: 'الموبايل',
  gradeId: 'الصف',
  guardianName: 'اسم ولي الأمر',
  guardianPhone: 'موبايل ولي الأمر',
  guardianRelation: 'صلة القرابة',
  school: 'المدرسة',
  notes: 'الملاحظات',
  joinedOn: 'تاريخ الالتحاق',
};

/** The account fields that can be edited; the password itself is never recorded. */
const accountFields: Record<string, string> = {
  fullName: 'الاسم',
  email: 'البريد الإلكتروني',
  phone: 'الموبايل',
  password: 'كلمة المرور',
};

function changedFields(value: unknown, fields: Record<string, string>): string {
  const names = Array.isArray(value) ? value.map((f) => fields[text(f)] ?? text(f)) : [];
  return names.length ? `تعديل ${names.join('، ')}` : 'بدون تغيير في البيانات';
}

const imageNames: Record<string, string> = {
  'settings.logo_set': 'الشعار',
  'settings.logo_removed': 'الشعار',
  'settings.login_image_set': 'صورة صفحة الدخول',
  'settings.login_image_removed': 'صورة صفحة الدخول',
};

/** The parts of the centre's look one save can change, by the name the server records. */
const brandingSections: [string, string][] = [
  ['General', 'التخطيط والدخول'],
  ['Colors', 'الألوان الأساسية'],
  ['TextColors', 'ألوان النصوص والخلفيات'],
  ['Fonts', 'الخطوط'],
  ['Shape', 'الشكل والحواف'],
  ['Themes', 'الثيمات الجاهزة'],
];

/** Older entries hold the main colour alone; newer ones hold each part that was saved. */
function brandingChange(d: Details): string {
  const colour = (value: unknown): string => text(value) || 'اللون الافتراضي';
  if ('primaryColor' in d) {
    return colour(d['primaryColor']);
  }
  // Isolated, so the code keeps its "#" in front inside the Arabic line.
  const code = (value: unknown): string =>
    text(value) ? `\u2066${text(value)}\u2069` : colour(null);
  const part = (key: string): Details | null => {
    const value = d[key];
    return value && typeof value === 'object' ? (value as Details) : null;
  };
  const themeName = (id: unknown): string | null =>
    themes.find((t) => t.id === text(id))?.nameAr ?? null;
  const parts = brandingSections
    .filter(([key]) => key in d)
    .map(([key, name]) => {
      if (key === 'Colors' && part(key)) {
        return `${name}: ${code(part(key)!['primaryColor'])}`;
      }
      const chosen = key === 'Themes' ? themeName(part(key)?.['default']) : null;
      return chosen ? `${name}: ${chosen}` : name;
    });
  return parts.join('، ') || colour(null);
}

/**
 * One line in Arabic describing what the entry changed. Never empty: an entry with
 * nothing to add falls back to what it acted on.
 */
export function describeAudit(item: AuditItem): string {
  return describe(item) || fallback(item);
}

function fallback(item: AuditItem): string {
  return item.entityRef
    ? `${auditActionName(item.action)} رقم ${item.entityRef}`
    : auditActionName(item.action);
}

function describe(item: AuditItem): string {
  const d = parse(item.details);
  const ref = item.entityRef ?? '';
  switch (item.action) {
    case 'payments.created':
      return `إيصال رقم ${ref} بمبلغ ${money(d['amountPiasters'])}`;
    case 'payments.voided':
      return withReason(`إيصال رقم ${ref} بمبلغ ${money(d['amountPiasters'])}`, d['reason']);
    case 'payments.refunded':
      return withReason(
        `${money(d['amountPiasters'])} من إيصال رقم ${ref} عن ${formatMonth(text(d['month']))}`,
        d['reason'],
      );
    case 'payments.reminder_sent':
      return `${text(d['fullName'])}، المستحق ${money(d['remainingPiasters'])}`;
    case 'students.absence_reminder_sent':
      return `${text(d['fullName'])}، غياب ${countOf(Number(d['absent']), 'sessions')} بدون عذر في ${formatMonth(text(d['month']))}`;
    case 'students.report_link_created':
    case 'students.report_link_revoked':
      return `${text(d['fullName'])}، ${formatMonth(text(d['month']))}`;
    case 'settings.list_exported':
      return `قائمة ${exportListNames[text(d['list'])] ?? text(d['list'])}، عدد الصفوف ${text(d['rows'])}`;
    case 'settings.reminder_template_set':
      return d['isDefault'] === true ? 'الرجوع للرسالة الأصلية' : 'رسالة خاصة بالسنتر';
    case 'expenses.created':
      return `مصروف رقم ${ref}، ${expenseCategoryName(d['category'])}، بمبلغ ${money(d['amountPiasters'])}: ${text(d['description'])}`;
    case 'expenses.voided':
      return withReason(`مصروف رقم ${ref} بمبلغ ${money(d['amountPiasters'])}`, d['reason']);
    case 'payroll.rule_set':
      return (
        `${text(d['group'])}: ${describeRule(ruleOf(d))}` +
        (d['from'] ? ` من ${formatMonth(text(d['from']))}` : '')
      );
    case 'payroll.rule_change_cancelled':
      return `${text(d['group'])}: إلغاء التغيير المقرر من ${formatMonth(text(d['from']))}`;
    case 'payroll.payout_created':
      return `صرف رقم ${ref} لـ${text(d['teacher'])} عن ${formatMonth(text(d['month']))} بمبلغ ${money(d['amountPiasters'])}`;
    case 'payroll.payout_voided':
      return withReason(
        `صرف رقم ${ref} لـ${text(d['teacher'])} بمبلغ ${money(d['amountPiasters'])}`,
        d['reason'],
      );
    case 'exams.created':
    case 'exams.updated':
      return `${text(d['title'])}، ${text(d['group'])}، يوم ${formatDate(text(d['heldOn']))}، من ${score(d['maxScore'])}`;
    case 'exams.deleted':
      return `${text(d['title'])}، ${text(d['group'])}، ومعه ${count(d['results'], 'results')}`;
    case 'exams.results_saved':
      return `${text(d['title'])}، ${text(d['group'])}: حضر ${text(d['sat'])} وغاب ${text(d['absent'])}`;
    case 'charges.generated':
      return `شهر ${formatMonth(ref)}: ${count(d['created'], 'newCharges')}`;
    case 'charges.discount_set':
      return withReason(
        `خصم ${money(d['discountPiasters'])} على اشتراك شهر ${formatMonth(text(d['month']))}`,
        d['reason'],
      );
    case 'charges.sibling_discount_set':
      return d['kind']
        ? `خصم ${siblingDiscountValue(d)}، ${d['allSiblings'] ? 'لكل الإخوة' : 'من الأخ الثاني'}`
        : 'إلغاء خصم الإخوة';
    case 'charges.sibling_discount_student_set':
      return `${text(d['name'])}: ${d['excluded'] ? 'مستثنى من خصم الإخوة' : 'رجع لخصم الإخوة'}`;
    case 'alerts.settings_set':
      return `غياب ${count(d['absencesInARow'], 'ofSessions')} ورا بعض، والباقي من الاشتراكات بعد يوم ${text(d['dueAfterDay'])}`;
    case 'books.month_closed':
      return `شهر ${formatMonth(ref)}`;
    case 'books.month_reopened':
      return withReason(`شهر ${formatMonth(ref)}`, d['reason']);
    case 'students.student_archived':
    case 'students.student_restored':
    case 'students.group_archived':
    case 'students.group_restored':
      return text(d['name']);
    case 'students.student_created':
      return `${text(d['name'])}، ${text(d['grade'])}، التحق يوم ${formatDate(text(d['joinedOn']))}`;
    case 'students.students_imported':
      return [count(d['count'], 'students'), text(d['file']) && `من ملف ${text(d['file'])}`]
        .filter(Boolean)
        .join(' ');
    case 'students.student_updated':
      return `${text(d['name'])}: ${changedFields(d['changed'], studentFields)}`;
    case 'students.teacher_created':
      return text(d['name']);
    case 'students.group_created':
      return `${text(d['name'])}، ${text(d['subject'])}، ${text(d['grade'])}، مع ${text(d['teacher'])}، ${money(d['monthlyFeePiasters'])} شهريًا`;
    case 'students.enrolled':
      return `${text(d['studentName'])} في ${text(d['group'])} من يوم ${formatDate(text(d['enrolledOn']))}${d['fromWaitingList'] ? '، من قائمة الانتظار' : ''}`;
    case 'students.waiting_added':
    case 'students.waiting_removed':
      return `${text(d['studentName'])} في ${text(d['group'])}${d['note'] ? `: ${text(d['note'])}` : ''}`;
    case 'students.attendance_saved':
      return `${text(d['group'])}، يوم ${formatDate(text(d['date']))}: حضر ${text(d['present'])} وغاب ${text(d['absent'])} وبعذر ${text(d['excused'])}`;
    case 'students.attendance_scanned':
      return `${text(d['fullName'])} في ${text(d['group'])}، يوم ${formatDate(text(d['date']))}`;
    case 'students.session_cancelled':
    case 'students.session_make_up_added':
    case 'students.session_change_undone': {
      const time = d['startTime']
        ? ` من ${formatTime(text(d['startTime']))} إلى ${formatTime(text(d['endTime']))}`
        : '';
      const kind = d['makeUp'] === true ? 'تعويضية' : 'ملغية';
      const reason = d['reason'] ? `: ${text(d['reason'])}` : '';
      return `${text(d['group'])}، حصة ${kind} يوم ${formatDate(text(d['date']))}${time}${reason}`;
    }
    case 'students.enrollment_ended':
      return `${text(d['studentName'])}، آخر يوم ${formatDate(text(d['leftOn']))}`;
    case 'settings.feature_set':
      return `${featureNames[ref] ?? ref}: ${d['enabled'] ? 'تشغيل' : 'إيقاف'}`;
    case 'settings.password_changed':
      // Older entries hold only the account's number.
      return text(d['fullName']) || `الحساب رقم ${ref}`;
    case 'settings.logo_set':
    case 'settings.login_image_set':
      return [imageNames[item.action], imageSize(d['bytes'])].filter(Boolean).join('، ');
    case 'settings.logo_removed':
    case 'settings.login_image_removed':
      return imageNames[item.action];
    case 'settings.branding_set':
      return brandingChange(d);
    case 'settings.staff_added':
      return `${text(d['fullName'])}، ${roleName(text(d['role']))}`;
    case 'settings.staff_role_set':
      return `${text(d['fullName'])}: من ${roleName(text(d['from']))} إلى ${roleName(text(d['to']))}`;
    case 'settings.staff_permissions_set':
      return staffPermissionsChange(text(d['fullName']), d['added'], d['removed']);
    case 'settings.staff_master_set':
      return `${text(d['fullName'])}: ${d['master'] ? 'أصبح مدير ماستر' : 'أصبح مديرًا عاديًا'}`;
    case 'settings.staff_title_set':
      return `${text(d['fullName'])}: ${text(d['title']) || 'صلاحيات خاصة'}`;
    case 'settings.staff_title_added':
    case 'settings.staff_title_removed':
      return text(d['name']);
    case 'settings.staff_title_updated':
      return staffPermissionsChange(text(d['name']), d['added'], d['removed']);
    case 'platform.manager_owner_set':
      return text(d['fullName']);
    case 'settings.staff_removed':
    case 'settings.staff_deactivated':
    case 'settings.staff_reactivated':
    case 'settings.staff_password_set':
      return text(d['fullName']);
    case 'settings.teacher_account_added':
    case 'settings.teacher_account_removed':
    case 'settings.teacher_account_deactivated':
    case 'settings.teacher_account_reactivated':
    case 'settings.teacher_account_password_set':
      return text(d['fullName']);
    case 'settings.teacher_account_phones_set':
      return `${text(d['fullName'])}: ${d['showStudentPhones'] ? 'تظهر له أرقام الطلاب' : 'لا تظهر له أرقام الطلاب'}`;
    case 'platform.centre_created':
      return `${text(d['name'])}، ${text(d['hostName'])}`;
    case 'platform.centre_updated':
      return text(d['name']);
    case 'platform.status_set':
      return d['status'] === 'Suspended' ? centreStatusNames[2] : centreStatusNames[1];
    case 'platform.plan_set':
      return planName(text(d['plan']));
    case 'platform.domain_added':
    case 'platform.domain_removed':
    case 'platform.domain_primary_set':
      return ref;
    case 'settings.staff_updated':
    case 'platform.manager_updated':
      return `${text(d['fullName'])}: ${changedFields(d['changed'], accountFields)}`;
    case 'platform.manager_added':
    case 'platform.manager_deactivated':
    case 'platform.manager_reactivated':
    case 'platform.manager_removed':
    case 'platform.manager_password_set':
    case 'platform.account_password_set':
      return text(d['fullName']);
    case 'platform.billing_period_added':
    case 'platform.billing_period_updated':
    case 'platform.billing_period_removed':
      return `${planName(text(d['plan']))}، ${money(d['pricePiasters'])}، من ${formatDate(text(d['startsOn']) || null)} إلى ${formatDate(text(d['endsOn']) || null)}`;
    case 'platform.billing_payment_added':
    case 'platform.billing_payment_removed':
      return [
        money(d['amountPiasters']),
        formatDate(text(d['paidOn']) || null),
        paymentMethodNames[d['method'] as PaymentMethod] ?? '',
      ]
        .filter(Boolean)
        .join('، ');
    case 'platform.billing_reminder_sent':
      return `${text(d['fullName'])}، مغطى حتى ${formatDate(text(d['coveredUntil']) || null)}`;
    case 'platform.billing_settings_set':
      return text(d['issuerName']);
    case 'platform.offline_code_made':
      return text(d['name']);
    case 'platform.offline_codes_imported':
      return count(d['count'], 'codes');
    case 'platform.offline_package_set':
      return ref;
    case 'platform.limit_set':
      return `${text(d['name']) || ref}: من ${limitText(d['old'])} إلى ${limitText(d['new'])}`;
    default:
      return '';
  }
}

/** An uploaded image's size, in KB. */
function imageSize(value: unknown): string {
  return typeof value === 'number'
    ? `${new Intl.NumberFormat('ar-EG-u-nu-latn').format(Math.max(1, Math.round(value / 1024)))} ك.ب`
    : '';
}

/** A limit as the audit stored it: a number, or "unlimited". */
function limitText(value: unknown): string {
  return value === 'unlimited' || value === undefined || value === null
    ? 'بلا حد'
    : new Intl.NumberFormat('ar-EG-u-nu-latn').format(Number(value));
}

/** "اسم: أضيف تسجيل الدفع، إلغاء إيصال · سُحب الامتحانات والدرجات". */
function staffPermissionsChange(name: string, added: unknown, removed: unknown): string {
  const names = (keys: unknown) =>
    (Array.isArray(keys) ? keys : []).map((k) => permissionName(String(k))).join('، ');
  const parts = [
    names(added) && `أضيف ${names(added)}`,
    names(removed) && `سُحب ${names(removed)}`,
  ].filter(Boolean);
  return parts.length > 0 ? `${name}: ${parts.join(' · ')}` : name;
}
