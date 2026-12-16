import { AuditArea, AuditItem } from '../core/api/models';
import { featureNames } from '../core/features';
import { formatScore } from '../core/api/exams.api';
import { expenseCategoryName } from '../core/api/expenses.api';
import { PayKind, PayRule, describeRule } from '../core/api/payroll.api';
import {
  centreStatusNames,
  formatDate,
  formatMoney,
  formatMonth,
  planName,
  roleName,
} from './format';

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

const actionNames: Record<string, string> = {
  'payments.created': 'تسجيل دفعة',
  'payments.voided': 'إلغاء دفعة',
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
  'books.month_closed': 'إقفال شهر',
  'books.month_reopened': 'إعادة فتح شهر',
  'students.student_archived': 'أرشفة طالب',
  'students.student_restored': 'استعادة طالب',
  'students.group_archived': 'أرشفة مجموعة',
  'students.group_restored': 'استعادة مجموعة',
  'students.enrollment_ended': 'إنهاء اشتراك طالب في مجموعة',
  'settings.feature_set': 'تغيير ميزة',
  'settings.password_changed': 'تغيير كلمة المرور',
  'settings.branding_set': 'تعديل شكل السنتر',
  'settings.logo_set': 'رفع الشعار',
  'settings.logo_removed': 'حذف الشعار',
  'settings.login_image_set': 'رفع صورة صفحة الدخول',
  'settings.login_image_removed': 'حذف صورة صفحة الدخول',
  'settings.staff_added': 'إضافة حساب',
  'settings.staff_role_set': 'تغيير صلاحية حساب',
  'settings.staff_deactivated': 'إيقاف حساب',
  'settings.staff_reactivated': 'تفعيل حساب',
  'settings.staff_password_set': 'كلمة مرور مؤقتة لحساب',
  'platform.centre_created': 'إنشاء السنتر',
  'platform.centre_updated': 'تعديل بيانات السنتر',
  'platform.status_set': 'تغيير حالة السنتر',
  'platform.plan_set': 'تغيير الخطة',
  'platform.domain_added': 'إضافة نطاق',
  'platform.domain_removed': 'حذف نطاق',
  'platform.domain_primary_set': 'تعيين النطاق الأساسي',
  'platform.manager_added': 'إضافة مدير',
  'platform.limit_set': 'تغيير حد',
};

export function auditActionName(action: string): string {
  return actionNames[action] ?? action;
}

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

/** One line in Arabic describing what the entry changed. */
export function describeAudit(item: AuditItem): string {
  const d = parse(item.details);
  const ref = item.entityRef ?? '';
  switch (item.action) {
    case 'payments.created':
      return `إيصال رقم ${ref} بمبلغ ${money(d['amountPiasters'])}`;
    case 'payments.voided':
      return withReason(`إيصال رقم ${ref} بمبلغ ${money(d['amountPiasters'])}`, d['reason']);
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
      return `${text(d['title'])}، ${text(d['group'])}، ومعه ${text(d['results'])} نتيجة`;
    case 'exams.results_saved':
      return `${text(d['title'])}، ${text(d['group'])}: حضر ${text(d['sat'])} وغاب ${text(d['absent'])}`;
    case 'charges.generated':
      return `شهر ${formatMonth(ref)}: ${text(d['created'])} اشتراك جديد`;
    case 'charges.discount_set':
      return withReason(
        `خصم ${money(d['discountPiasters'])} على اشتراك شهر ${formatMonth(text(d['month']))}`,
        d['reason'],
      );
    case 'books.month_closed':
      return `شهر ${formatMonth(ref)}`;
    case 'books.month_reopened':
      return withReason(`شهر ${formatMonth(ref)}`, d['reason']);
    case 'students.student_archived':
    case 'students.student_restored':
    case 'students.group_archived':
    case 'students.group_restored':
      return text(d['name']);
    case 'students.enrollment_ended':
      return `${text(d['studentName'])}، آخر يوم ${formatDate(text(d['leftOn']))}`;
    case 'settings.feature_set':
      return `${featureNames[ref] ?? ref}: ${d['enabled'] ? 'تشغيل' : 'إيقاف'}`;
    case 'settings.branding_set':
      return text(d['primaryColor']) || 'اللون الافتراضي';
    case 'settings.staff_added':
      return `${text(d['fullName'])}، ${roleName(text(d['role']))}`;
    case 'settings.staff_role_set':
      return `${text(d['fullName'])}: من ${roleName(text(d['from']))} إلى ${roleName(text(d['to']))}`;
    case 'settings.staff_deactivated':
    case 'settings.staff_reactivated':
    case 'settings.staff_password_set':
      return text(d['fullName']);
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
    case 'platform.manager_added':
      return text(d['fullName']);
    case 'platform.limit_set':
      return `${text(d['name']) || ref}: من ${limitText(d['old'])} إلى ${limitText(d['new'])}`;
    default:
      return '';
  }
}

/** A limit as the audit stored it: a number, or "unlimited". */
function limitText(value: unknown): string {
  return value === 'unlimited' || value === undefined || value === null
    ? 'بلا حد'
    : new Intl.NumberFormat('ar-EG').format(Number(value));
}
